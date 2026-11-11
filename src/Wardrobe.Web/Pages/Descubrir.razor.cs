using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.JSInterop;
using Wardrobe.Domain;
using Wardrobe.Today;
using Wardrobe.Web.Auth;
using Wardrobe.Web.Discover;
using Wardrobe.Web.Media;
using Wardrobe.Web.State;

namespace Wardrobe.Web.Pages;

public partial class Descubrir
{
    private readonly DiscoverSession _session = new();
    private readonly CancellationTokenSource _lifetime = new();
    private CancellationTokenSource? _build;
    private List<DiscoverCard> _cards = [];
    private bool _loading = true, _hasAccess, _busy, _reviewing, _partial, _disposed, _occasionOpen, _helpOpen;
    private int _generation;
    private CancellationTokenSource? _prefetchCancellation;
    private Task _prefetch = Task.CompletedTask;
    private string? _notice;
    private OutfitOccasion _occasion = OutfitOccasion.Daily;
    private ElementReference _root;
    private DiscoverGestureInterop? _gesture;
    private DotNetObjectReference<Descubrir>? _reference;
    private DiscoverCard? Current => _cards.FirstOrDefault();

    protected override async Task OnInitializedAsync()
    {
        try
        {
        _hasAccess = await Authentication.GetAvailabilityAsync(_lifetime.Token) == AuthenticationAvailability.Authenticated;
        if (_hasAccess)
        {
            await Wardrobe.LoadAsync(_lifetime.Token);
            _session.Bind(Wardrobe.Local.DeviceId);
            await Wardrobe.SynchronizeAsync(_lifetime.Token);
            _hasAccess = Wardrobe.Local.IsOfflineEligible && Wardrobe.LastSyncStatus != Sync.SyncStatus.AuthenticationRequired;
        }
        if (_disposed) return;
        Wardrobe.Changed += CatalogChanged;
        if (_hasAccess) await LoadDeckAsync(); else _loading = false;
        }
        catch (OperationCanceledException) when (_disposed) { }
    }
    protected override async Task OnAfterRenderAsync(bool firstRender)
    {
        if (!firstRender || _disposed) return;
        _gesture = new(Javascript); _reference = DotNetObjectReference.Create(this);
        await _gesture.InitializeAsync(_root, _reference);
    }
    private async Task LoadDeckAsync()
    {
        _build?.Cancel(); _build?.Dispose();
        _build = CancellationTokenSource.CreateLinkedTokenSource(_lifetime.Token);
        var generation = ++_generation; var catalog = Wardrobe.Local;
        _session.Bind(catalog.DeviceId); _loading = true;
        try
        {
            var batch = await DiscoverDeckBuilder.BuildAsync(catalog, _occasion, _session.Shown, _build.Token, _reviewing, _session.Turn);
            if (_disposed || generation != _generation || Wardrobe.Local.DeviceId != catalog.DeviceId) return;
            _cards = batch.Cards.ToList(); _partial = batch.IsPartial;
            StartPrefetch();
        }
        catch (OperationCanceledException) { }
        catch (Exception e) when (e is InvalidOperationException or ArgumentException)
        { if (!_disposed) _notice = "No se pudieron preparar las ideas. Prueba otra ocasión."; }
        finally { if (!_disposed && generation == _generation) _loading = false; }
    }
    private async void CatalogChanged()
    {
        try { await InvokeAsync(async () => {
            if (_disposed) return;
            if (Wardrobe.Local.DeviceId != _session.DeviceId || !Wardrobe.Local.IsOfflineEligible)
            { _build?.Cancel(); ++_generation; _cards.Clear(); _session.Bind(Wardrobe.Local.DeviceId); _hasAccess = false; _loading = false; }
            else if (!_busy) await LoadDeckAsync();
            StateHasChanged();
        }); }
        catch (Exception error) { if (!_disposed) await DispatchExceptionAsync(error); }
    }
    [JSInvokable] public async Task DiscoverInvalidated()
    {
        if (!_disposed) await InvokeAsync(() => Wardrobe.LoadAsync(_lifetime.Token));
    }
    [JSInvokable] public Task SwipeDiscover(string key, bool liked) => InvokeAsync(async () =>
    {
        if (Current?.Key == key) await VoteAsync(liked);
        if (!_disposed) StateHasChanged();
    });
    private async Task VoteAsync(bool liked)
        => await SaveVoteAsync(liked ? OutfitPreferenceValue.Like : OutfitPreferenceValue.Dislike);
    [JSInvokable] public Task SuperLikeDiscover(string key) => InvokeAsync(async () =>
    {
        if (Current?.Key == key) await SuperLikeAsync();
        if (!_disposed) StateHasChanged();
    });
    private Task SuperLikeAsync() => Wardrobe.CanSuperLike ? SaveVoteAsync(OutfitPreferenceValue.Like, true) : Task.CompletedTask;
    private Task RemoveVoteAsync() => SaveVoteAsync(null);
    private async Task SaveVoteAsync(OutfitPreferenceValue? value, bool isSuperLike = false)
    {
        if (_busy || _loading || !Wardrobe.CanDiscoverVote || Current is not { } card) return;
        _busy = true; _notice = null;
        try
        {
            if (value is { } reaction && _gesture is not null)
                await _gesture.DismissAsync(card.Key, reaction == OutfitPreferenceValue.Like, isSuperLike);
            if (_disposed || Current?.Key != card.Key || Wardrobe.Local.DeviceId != _session.DeviceId) return;
            var receipt = await Wardrobe.SetDiscoverPreferenceAsync(card.ItemIds, value, _lifetime.Token, isSuperLike);
            if (_disposed || Wardrobe.Local.DeviceId != _session.DeviceId) return;
            if (receipt is not null) { _session.LastVote = receipt; _session.LastCard = card; }
            _session.Advance(card); _cards.Remove(card);
            _notice = "Valoración guardada en este dispositivo.";
            StartPrefetch();
        }
        catch (Exception e) when (e is InvalidOperationException or IOException or JSException)
        { if (!_disposed) _notice = e is InvalidOperationException ? e.Message : "No se guardó la valoración. Vuelve a intentarlo."; }
        catch (OperationCanceledException) when (_disposed) { }
        finally
        {
            if (!_disposed)
            {
                try { if (_gesture is not null && Current?.Key == card.Key) await _gesture.RestoreAsync(card.Key); }
                finally { _busy = false; }
            }
        }
    }
    private Task SkipAsync()
    {
        if (_busy || _loading || Current is not { } card) return Task.CompletedTask;
        _session.Advance(card); _cards.Remove(card); _notice = null;
        StartPrefetch(); return Task.CompletedTask;
    }
    private async Task UndoAsync()
    {
        if (_busy || _session.LastVote is not { } receipt || _session.LastCard is not { } card) return;
        _busy = true;
        try
        {
            await Wardrobe.UndoDiscoverPreferenceAsync(receipt, _lifetime.Token);
            if (_disposed || Wardrobe.Local.DeviceId != _session.DeviceId) return;
            _session.Shown.Remove(card.Key);
            _cards.RemoveAll(c => c.Key == card.Key);
            if (DiscoverDeckBuilder.CanRestoreCard(card, Wardrobe.Local)) _cards.Insert(0, card);
            else
            {
                _cards.Clear();
                await LoadDeckAsync();
            }
            _session.LastVote = null; _session.LastCard = null; _notice = "Valoración anterior recuperada.";
        }
        catch (Exception e) when (e is InvalidOperationException or IOException or JSException) { if (!_disposed) _notice = e.Message; }
        catch (OperationCanceledException) when (_disposed) { }
        finally { if (!_disposed) _busy = false; }
    }
    private Task KeyAsync(KeyboardEventArgs e) => e.Key switch { "ArrowRight" => VoteAsync(true), "ArrowLeft" => VoteAsync(false), "ArrowUp" => SuperLikeAsync(), _ => Task.CompletedTask };
    private string VoteLabel(string key) => Wardrobe.Local.OutfitPreferences.GetValueOrDefault(key) is { IsSuperLike: true } ? "★ Superlike" :
        Wardrobe.Local.OutfitPreferences.GetValueOrDefault(key)?.Value == OutfitPreferenceValue.Like ? "Me gusta" : "No me gusta";
    private async Task ToggleReviewAsync() { if (_busy) return; _reviewing = !_reviewing; _session.Reset(); _notice = null; await LoadDeckAsync(); }
    private async Task SelectOccasionAsync(OutfitOccasion occasion)
    { if (!_busy && Enum.IsDefined(occasion)) { _occasion = occasion; _occasionOpen = false; _session.Reset(); _notice = null; await LoadDeckAsync(); } }
    private async Task PrefetchNextAsync(CancellationToken ct)
    {
        if (_cards.Skip(1).FirstOrDefault() is not { } next) return;
        foreach (var photo in next.ItemIds.Select(id => Wardrobe.FindGarmentSnapshot(id)?.Photos.FirstOrDefault(p => p.Role == PhotoRole.Front)).OfType<Contracts.PhotoSnapshot>())
            try { await Media.EnsureAsync(photo, MediaDemand.StudioOnly, ct); }
            catch (Exception e) when (e is IOException or JSException or HttpRequestException or OperationCanceledException) { }
    }
    private void StartPrefetch()
    {
        _prefetchCancellation?.Cancel(); _prefetchCancellation?.Dispose();
        _prefetchCancellation = CancellationTokenSource.CreateLinkedTokenSource(_lifetime.Token);
        _prefetchCancellation.CancelAfter(TimeSpan.FromSeconds(8));
        _prefetch = PrefetchNextAsync(_prefetchCancellation.Token);
    }
    private OutfitFeedback Feedback(DiscoverCard card)
    {
        var pieces = WebCatalogMapper.ToDomain(card.ItemIds.Select(Wardrobe.FindGarmentSnapshot).OfType<Contracts.GarmentSnapshot>()).ToArray();
        return OutfitFeedbackService.Evaluate(pieces, null, card.Occasion, null, global::Wardrobe.Today.Models.TodayClimateContext.Empty, DateTimeOffset.UtcNow, card.ItemIds.Count - pieces.Length);
    }
    private static string OriginLabel(DiscoverOrigin origin) => origin switch { DiscoverOrigin.Worn => "Ya lo has usado", DiscoverOrigin.Saved => "De tus outfits guardados", _ => "Una idea nueva" };
    public async ValueTask DisposeAsync()
    {
        _disposed = true; Wardrobe.Changed -= CatalogChanged; _lifetime.Cancel(); _build?.Cancel(); _build?.Dispose();
        _prefetchCancellation?.Cancel(); await _prefetch; _prefetchCancellation?.Dispose();
        if (_gesture is not null) await _gesture.DisposeAsync(); _reference?.Dispose(); _lifetime.Dispose();
    }
}
