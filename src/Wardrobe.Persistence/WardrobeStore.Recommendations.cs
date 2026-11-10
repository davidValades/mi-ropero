using System.Globalization;
using Wardrobe.Contracts;

namespace Wardrobe.Persistence;

public sealed partial class WardrobeStore
{
    /// <summary>Read-only learning evidence. Calendar projections and usage envelopes are not loaded.</summary>
    public IReadOnlyList<WearLookSnapshot> GetRecommendationWearLooks(DateOnly day)
    {
        using var db = OpenConnection();
        using var transaction = db.BeginTransaction(deferred: true);
        var headers = new List<RecommendationLookHeader>();
        using (var command = db.CreateCommand())
        {
            command.Transaction = transaction;
            command.CommandText = """
                SELECT id, worn_date, source_outfit_id, source_outfit_name, version, phase
                FROM wear_looks
                WHERE is_deleted = 0 AND hidden = 0 AND worn_date <= $day
                ORDER BY worn_date, id;
                """;
            AddParameter(command, "$day", day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));
            using var rows = command.ExecuteReader();
            while (rows.Read())
            {
                if (!Guid.TryParse(rows.GetString(0), out var id) || id == Guid.Empty ||
                    !DateOnly.TryParseExact(rows.GetString(1), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date) ||
                    date == default || date > day) continue;
                var phase = (WearLookPhase)rows.GetInt32(5);
                if (phase is not (WearLookPhase.Pending or WearLookPhase.AwaitingRevision or WearLookPhase.Accepted)) continue;
                headers.Add(new(id, date, rows.IsDBNull(2) ? null : rows.GetString(2),
                    rows.IsDBNull(3) ? null : rows.GetString(3), rows.GetInt64(4), phase));
            }
        }

        var items = new Dictionary<Guid, List<string>>();
        var activeMembers = new HashSet<(Guid Look, string Item)>();
        using (var command = db.CreateCommand())
        {
            command.Transaction = transaction;
            command.CommandText = """
                SELECT i.look_id, i.item_id,
                    EXISTS(SELECT 1 FROM wear_history w WHERE w.item_id = i.item_id AND w.worn_date = l.worn_date)
                FROM wear_look_items i JOIN wear_looks l ON l.id = i.look_id
                WHERE l.is_deleted = 0 AND l.hidden = 0 AND l.worn_date <= $day
                ORDER BY i.look_id, i.position;
                """;
            AddParameter(command, "$day", day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));
            using var rows = command.ExecuteReader();
            while (rows.Read())
            {
                if (!Guid.TryParse(rows.GetString(0), out var id)) continue;
                if (!items.TryGetValue(id, out var members)) items[id] = members = [];
                var member = rows.GetString(1);
                members.Add(member);
                if (rows.GetInt32(2) != 0) activeMembers.Add((id, member));
            }
        }

        // These narrow rows preserve original operation/group identity across undo and
        // rewear. No usage payload is needed, even when unrelated source history is large.
        var sources = new List<RecommendationWearSource>();
        using (var command = db.CreateCommand())
        {
            command.Transaction = transaction;
            command.CommandText = """
                SELECT rowid, operation_id, entity_id, group_id, is_current, is_undone, rejection_detail
                FROM wear_sources ORDER BY rowid;
                """;
            using var rows = command.ExecuteReader();
            while (rows.Read())
            {
                if (!Guid.TryParse(rows.GetString(1), out var operation) || !Guid.TryParse(rows.GetString(3), out var group)) continue;
                sources.Add(new(rows.GetInt64(0), operation, rows.GetString(2), group,
                    rows.GetInt32(4) != 0, rows.GetInt32(5) != 0, !rows.IsDBNull(6)));
            }
        }

        var groups = sources.ToLookup(s => s.GroupId);
        var entities = sources.GroupBy(s => s.EntityId, StringComparer.Ordinal)
            .ToDictionary(g => g.Key, g => g.ToArray(), StringComparer.Ordinal);
        var result = new List<WearLookSnapshot>();
        foreach (var header in headers)
        {
            if (!items.TryGetValue(header.Id, out var members) || members.Count is < 2 or > 100 ||
                members.Any(string.IsNullOrWhiteSpace) || members.Distinct(StringComparer.Ordinal).Count() != members.Count) continue;
            var ownSources = groups[header.Id].ToArray();
            if (ownSources.Length == 0)
            {
                // Remote canonical captures are valid without local individual history.
                // A local pending row without any durable source proof cannot teach taste.
                if (header.Phase != WearLookPhase.Accepted || header.Version < 1) continue;
            }
            else
            {
                if (ownSources.Any(s => !Usable(s))) continue;
                var firstSource = ownSources[0].Sequence;
                var ownedEntities = ownSources.Select(s => s.EntityId).ToHashSet(StringComparer.Ordinal);
                var date = header.Day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
                var valid = true;
                foreach (var member in members)
                {
                    var entity = member + "|" + date;
                    if (ownedEntities.Contains(entity)) continue;
                    // Whole confirmation may reuse an earlier individual wear. Its
                    // original source is the last durable source before this atomic
                    // group's first insert, never a later same-day replacement.
                    var hasLocalSources = entities.TryGetValue(entity, out var history);
                    var original = hasLocalSources ? OriginalSourceBefore(history!, firstSource) : null;
                    if (original is not null ? !Usable(original) : hasLocalSources || !activeMembers.Contains((header.Id, member)))
                    {
                        // Known invalid or later replacement provenance cannot stand in
                        // for the original use. A reused remote/legacy member with no
                        // local source is valid while its captured wear remains active.
                        valid = false;
                        break;
                    }
                }
                if (!valid) continue;
            }
            result.Add(new(header.Id, header.Day, members, header.SourceOutfitId, header.SourceOutfitName, header.Version, false));
        }
        return Array.AsReadOnly(result.ToArray());
    }

    private static bool Usable(RecommendationWearSource source) => source.IsCurrent && !source.IsUndone && !source.Rejected;

    private static RecommendationWearSource? OriginalSourceBefore(RecommendationWearSource[] sources, long sequence)
    {
        var low = 0;
        var high = sources.Length;
        while (low < high)
        {
            var middle = low + (high - low) / 2;
            if (sources[middle].Sequence < sequence) low = middle + 1;
            else high = middle;
        }
        return low == 0 ? null : sources[low - 1];
    }

    private sealed record RecommendationLookHeader(Guid Id, DateOnly Day, string? SourceOutfitId, string? SourceOutfitName,
        long Version, WearLookPhase Phase);
    private sealed record RecommendationWearSource(long Sequence, Guid OperationId, string EntityId, Guid GroupId,
        bool IsCurrent, bool IsUndone, bool Rejected);
}
