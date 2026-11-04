using System.Globalization;
using Microsoft.AspNetCore.Components;
using Wardrobe.Contracts;
using Wardrobe.Domain;
using Wardrobe.Web.Offline;
using Wardrobe.Web.State;

namespace Wardrobe.Web.Components;

public partial class WearLookCalendar
{
    [Parameter] public IReadOnlyList<WearLookQueryEntry> Entries { get; set; } = [];
    [Parameter] public IReadOnlyList<WearSnapshot> History { get; set; } = [];
    [Parameter] public IReadOnlyDictionary<string, GarmentSnapshot> Garments { get; set; } = new Dictionary<string, GarmentSnapshot>();
    [Parameter] public DateOnly Today { get; set; }
    [Parameter] public bool ShowSuggestions { get; set; }
    [Parameter] public EventCallback OnWearChanged { get; set; }
    [Parameter] public EventCallback<DateOnly> OnTodayChanged { get; set; }
    [Parameter] public EventCallback<WearLookGarmentNavigation> OnOpenGarment { get; set; }
    private static readonly CultureInfo Spanish = CultureInfo.GetCultureInfo("es-ES");
    private static readonly string[] Weekdays = ["L", "M", "X", "J", "V", "S", "D"];
    private DateOnly _month, _selected, _lastToday;
    private int Offset => ((int)_month.DayOfWeek + 6) % 7;
    private IEnumerable<DateOnly> Days => Enumerable.Range(0, DateTime.DaysInMonth(_month.Year, _month.Month)).Select(_month.AddDays);
    private IReadOnlyList<WearLookQueryEntry> MonthEntries => WearLookHistory.ForMonth(Entries.Where(e => !e.Snapshot.IsDeleted)
            .Select(e => new WearLookEntry(e.Snapshot.Id, e.Snapshot.Date, e.Snapshot.ItemIds, e.Snapshot.SourceOutfitId, e.Snapshot.SourceOutfitName)), _month)
        .Select(l => Entries.First(e => e.Snapshot.Id == l.Id)).ToArray();
    private IReadOnlyList<WearLookQueryEntry> SelectedEntries => MonthEntries.Where(e => e.Snapshot.Date == _selected).ToArray();
    private IReadOnlyList<WearSnapshot> Legacy => History.Where(w => !w.IsDeleted && w.Date == _selected &&
        !SelectedEntries.Any(e => e.Snapshot.ItemIds.Contains(w.ItemId))).DistinctBy(w => w.ItemId).ToArray();
    protected override void OnParametersSet()
    {
        if (_month != default)
        {
            if (Today != _lastToday && _selected == _lastToday) { _selected = Today; _month = new(Today.Year, Today.Month, 1); }
            _lastToday = Today; return;
        }
        _lastToday = Today;
        _selected = Today == default ? DateOnly.FromDateTime(DateTime.Today) : Today;
        _month = new(_selected.Year, _selected.Month, 1);
    }
    private bool HasUsage(DateOnly day) => MonthEntries.Any(e => e.Snapshot.Date == day) || History.Any(w => !w.IsDeleted && w.Date == day);
    private void Select(DateOnly day) => _selected = day;
    private void MoveMonth(int direction) { _month = _month.AddMonths(direction); _selected = _month; }
    private GarmentSnapshot? Find(string id) => Garments.TryGetValue(id, out var garment) && !garment.IsDeleted ? garment : null;
    private static string Label(GarmentSnapshot garment) => garment.Model ?? garment.Category;
    private static string PhaseLabel(WearLookPhase phase) => phase switch {
        WearLookPhase.Pending => "Pendiente de sincronización", WearLookPhase.AwaitingRevision => "Esperando confirmación",
        WearLookPhase.NeedsReview => "Necesita revisión", _ => "" };
}
