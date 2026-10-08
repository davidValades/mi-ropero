using System.Text.Json;
using Wardrobe.Domain;
using Wardrobe.Web.Offline;
using Wardrobe.Web.State;

namespace Wardrobe.Web.Today;

/// <summary>Ephemeral, read-only analysis. Nothing here belongs to the sync snapshot.</summary>
public sealed class WardrobeGapState(ILocalWardrobeStore local, TimeProvider? clock = null) : IDisposable
{
    private readonly TimeProvider _clock = clock ?? TimeProvider.System;
    private CancellationTokenSource? _pending;
    private long _generation;
    private Guid? _device;
    private string? _fingerprint;
    private readonly HashSet<string> _hidden = new(StringComparer.Ordinal);
    public GapAnalysisResult? Result { get; private set; }
    public bool IsBusy { get; private set; }
    public string? Error { get; private set; }
    public event Action? Changed;

    // Includes versions AND semantic fields: local edits need not advance the remote version.
    // Sorted snapshots also cover deletions/photo changes without depending on the sync cursor.
    public static string Fingerprint(LocalWardrobeState catalog) => JsonSerializer.Serialize(new
    {
        catalog.DeviceId, catalog.IsOfflineEligible,
        Garments = catalog.Garments.Values.OrderBy(g => g.Id, StringComparer.Ordinal).ToArray()
    });

    public async Task AnalyzeAsync(LocalWardrobeState catalog, OutfitOccasion occasion, CancellationToken cancellationToken)
    {
        CancelPending(); var generation = ++_generation;
        if (_device != catalog.DeviceId) _hidden.Clear();
        _device = catalog.DeviceId; _fingerprint = Fingerprint(catalog);
        Result = null; Error = null; IsBusy = false;
        if (!catalog.IsOfflineEligible || catalog.DeviceId is null) { Changed?.Invoke(); return; }
        using var pending = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        _pending = pending; IsBusy = true; Changed?.Invoke();
        try
        {
            var job = WardrobeGapAnalyzer.Start(WebCatalogMapper.ToDomain(catalog.Garments.Values.Select(g => g with { Photos = [] })), occasion, _clock.GetUtcNow());
            while (!job.IsComplete)
            {
                // A real browser/event-loop turn before EVERY bounded chunk, including preselection.
                await Task.Delay(1, pending.Token);
                job.Step(pending.Token);
            }
            var latest = await local.ReadAsync(pending.Token);
            pending.Token.ThrowIfCancellationRequested();
            if (generation != _generation) return;
            if (!Matches(latest)) { Error = "Tu armario ha cambiado. Vuelve a revisar las ideas."; return; }
            Result = job.Result;
        }
        catch (OperationCanceledException) when (pending.IsCancellationRequested) { }
        catch (Exception) { if (generation == _generation) Error = "No se pudieron revisar los colores. Puedes seguir usando Hoy."; }
        finally
        {
            if (generation == _generation) { _pending = null; IsBusy = false; Changed?.Invoke(); }
        }
    }

    private bool Matches(LocalWardrobeState catalog) => catalog.IsOfflineEligible && catalog.DeviceId is not null &&
        catalog.DeviceId == _device && Fingerprint(catalog) == _fingerprint;

    public async Task<bool> ValidateExampleAsync(GapIdea idea, GapExample example, CancellationToken cancellationToken)
    {
        var generation = _generation; var result = Result;
        if (IsBusy || result is null || IsHidden(idea.Key) || !result.Ideas.Contains(idea) || !idea.Examples.Contains(example)) return false;
        var latest = await local.ReadAsync(cancellationToken);
        if (generation == _generation && Matches(latest) && example.ItemIds.All(id =>
            latest.Garments.TryGetValue(id, out var garment) && !garment.IsDeleted &&
            LaundryPolicy.EffectiveAvailability(garment.Availability, garment.Laundry, _clock.GetUtcNow()) == Availability.Available && garment.Condition != Condition.Damaged))
            return true;
        if (generation == _generation) { Result = null; Error = "Tu armario ha cambiado. Vuelve a revisar las ideas."; Changed?.Invoke(); }
        return false;
    }

    public void Hide(string key) { _hidden.Add(key); Changed?.Invoke(); }
    public bool IsHidden(string key) => _hidden.Contains(key);
    private void CancelPending() { _pending?.Cancel(); _pending = null; }
    public void Reset()
    {
        CancelPending(); ++_generation; _device = null; _fingerprint = null;
        Result = null; IsBusy = false; Error = null; _hidden.Clear(); Changed?.Invoke();
    }
    public void Dispose() => Reset();
}
