using System.Text.Json;
using Microsoft.Extensions.Logging;
using Wardrobe.Contracts;
using Wardrobe.Domain;
using Wardrobe.Today.Models;
using Wardrobe.Web.State;
using Wardrobe.Web.Today;
using SharedTodayIdeas = Wardrobe.Today.TodayOutfitService;

namespace Wardrobe.Web.Components;

public partial class TodayDashboard
{
    private sealed record PieceSwap(int CardIndex, TodayOutfitProposal Proposal, string ItemId, OutfitSlot Slot,
        string TriggerId, IReadOnlyList<GarmentSnapshot> Alternatives);

    private PieceSwap? _pieceSwap;
    private string? _pieceSwapNotice;

    private async Task OpenPieceSwapAsync(int index, TodayOutfitProposal proposal, string itemId, string triggerId)
    {
        if (_pieceSwap is not null || !CanSwap(index, proposal, itemId) || !await LoadSwapCatalogAsync()) return;
        if (_pieceSwap is not null || !CanSwap(index, proposal, itemId)) return;

        var slot = OutfitSlots.Resolve(Wardrobe.FindGarmentSnapshot(itemId)?.Category);
        var composer = SwapComposer(proposal, itemId, slot);
        _pieceSwapNotice = composer is null ? "La propuesta ha cambiado. Vuelve a cargar las ideas de hoy." : null;
        _pieceSwap = new(index, proposal, itemId, slot, triggerId,
            composer is null ? [] : SwapAlternatives(composer, slot, itemId, CurrentSwapClimate()));
    }

    private async Task ApplyPieceSwapAsync(string replacementId)
    {
        if (_pieceSwap is not { } swap || !swap.Alternatives.Any(item => item.Id == replacementId) || !await LoadSwapCatalogAsync())
            return;
        if (!ReferenceEquals(_pieceSwap, swap) || !CanSwap(swap.CardIndex, swap.Proposal, swap.ItemId)) return;

        var climate = CurrentSwapClimate();
        var composer = SwapComposer(swap.Proposal, swap.ItemId, swap.Slot);
        var alternatives = composer is null ? [] : SwapAlternatives(composer, swap.Slot, swap.ItemId, climate);
        if (composer is null || !alternatives.Any(item => item.Id == replacementId))
        {
            _pieceSwap = swap with { Alternatives = alternatives };
            _pieceSwapNotice = composer is null ? "La propuesta ha cambiado. Vuelve a cargar las ideas de hoy."
                : "Esa prenda ya no está disponible para este conjunto. Elige otra alternativa.";
            return;
        }

        composer.Choose(swap.Slot, replacementId);
        var proposal = swap.Proposal;
        var ids = proposal.ItemIds.Select(id => id == swap.ItemId ? replacementId : id).ToArray();
        var baseId = proposal.BaseId == swap.ItemId ? replacementId : proposal.BaseId;
        var pieces = composer.Build().Items;
        var (adjusted, reason) = SharedTodayIdeas.DescribeWeather(pieces, climate);
        var updated = proposal with
        {
            Key = JsonSerializer.Serialize(ids.Order(StringComparer.Ordinal).ToArray()),
            BaseId = baseId,
            ItemIds = ids,
            SourceOutfitId = null,
            Reason = reason,
            WeatherAdjusted = adjusted,
            Evaluation = OutfitQualityEvaluator.Evaluate(pieces, new(proposal.Occasion, null, baseId)),
            LastWorn = Wardrobe.Local.WearHistory
                .Where(wear => !wear.IsDeleted && wear.Date <= _day && ids.Contains(wear.ItemId, StringComparer.Ordinal))
                .Max(wear => (DateOnly?)wear.Date),
            IsPartial = false
        };
        var proposals = _proposals.ToArray();
        proposals[swap.CardIndex] = updated;
        _proposals = proposals;
        ClosePieceSwap();
    }

    private bool CanSwap(int index, TodayOutfitProposal proposal, string itemId) =>
        !_disposed && _hasAccess && !_preparingIdeas && !_cardWearBusy && _session is null && _garment is null &&
        index >= 0 && index < _proposals.Count && ReferenceEquals(_proposals[index], proposal) &&
        proposal.ItemIds.Contains(itemId, StringComparer.Ordinal) && !_fixedItemIds.Contains(itemId, StringComparer.Ordinal);

    private OutfitComposer? SwapComposer(TodayOutfitProposal proposal, string itemId, OutfitSlot slot)
    {
        if (slot == OutfitSlot.Unknown) return null;
        var session = OutfitEditorSession.FromProposal(Wardrobe.Local, proposal.BaseId, proposal.ItemIds, proposal.Occasion, Clock);
        if (!session.CanEdit || session.Issues.Count > 0 || session.Composer is not { } composer ||
            !composer.ActiveSlots.Contains(slot) || composer.Selected(slot)?.Id != itemId)
            return null;
        return composer.Build().Items.Count == proposal.ItemIds.Count ? composer : null;
    }

    private IReadOnlyList<GarmentSnapshot> SwapAlternatives(OutfitComposer composer, OutfitSlot slot, string itemId, TodayClimateContext climate)
    {
        var remaining = composer.Build().Items.Where(item => item.Id != itemId).ToArray();
        return composer.RecommendedCandidates(slot).Where(candidate => candidate.Item.Id != itemId)
            .OrderByDescending(candidate => SharedTodayIdeas.FitsWeather([.. remaining, candidate.Item], climate))
            .Select(candidate => Wardrobe.FindGarmentSnapshot(candidate.Item.Id))
            .OfType<GarmentSnapshot>().Select(garment => garment with { Availability = Availability.Available })
            .ToArray();
    }

    private TodayClimateContext CurrentSwapClimate() =>
        RecommendationWeatherSnapshot.Capture(Weather.Display, _day, Clock.GetUtcNow()).Climate;

    private async Task<bool> LoadSwapCatalogAsync()
    {
        try
        {
            await Wardrobe.LoadAsync(_lifetime.Token);
            return await CheckAccessAsync();
        }
        catch (OperationCanceledException) when (_lifetime.IsCancellationRequested) { }
        catch (Exception error)
        {
            Logger.LogWarning(error, "Unable to read the wardrobe for a Today piece replacement.");
            if (!_disposed)
            {
                const string message = "No se pudo revisar el armario. Vuelve a intentarlo.";
                if (_pieceSwap is null) _notice = message;
                else _pieceSwapNotice = message;
            }
        }
        return false;
    }

    private void ClosePieceSwap()
    {
        _pieceSwap = null;
        _pieceSwapNotice = null;
    }
}
