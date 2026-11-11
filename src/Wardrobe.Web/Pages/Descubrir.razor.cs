using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.JSInterop;
using Wardrobe.Domain;
using Wardrobe.Today;
using Wardrobe.Web.Auth;
using Wardrobe.Web.Discover;
using Wardrobe.Web.Media;
using Wardrobe.Web.Offline;
using Wardrobe.Web.State;
using Wardrobe.Web.Sync;

namespace Wardrobe.Web.Pages;

public partial class Descubrir
{
    private readonly DiscoverSession _session = new();
    private readonly CancellationTokenSource _lifetime = new();
    private CancellationTokenSource? _build;
    private List<DiscoverCard> _cards = [];
    private bool _loading = true, _hasAccess, _busy, _reviewing, _partial, _disposed, _occasionOpen, _helpOpen;
    private bool _loadError, _syncStarted, _gestureReady;
    private DiscoverDeckKey? _deckKey;
    private int _generation;
    private CancellationTokenSource? _prefetchCancellation;
    private Task _prefetch = Task.CompletedTask;
    private string? _notice;
    private OutfitOccasion _occasion = OutfitOccasion.Daily;
    private ElementReference _root;
    private DiscoverGestureInterop? _gesture;
    private Task? _gestureInitialization;
    private DotNetObjectReference<Descubrir>? _reference;
    private DiscoverCard? Current => _cards.FirstOrDefault();
    private bool CanVote => _gestureReady && !_busy && !_loading && _hasAccess && Current is not null && Wardrobe.CanDiscoverVote;

    protected override async Task OnInitializedAsync()
    {
        try
        {
            await Wardrobe.LoadAsync(_lifetime.Token);
            if (_disposed) return;
            _hasAccess = Wardrobe.Local.IsOfflineEligible && Wardrobe.Local.DeviceId is not null;
            if (_hasAccess)
            {
                _session.Bind(Wardrobe.Local.DeviceId);
                Wardrobe.Changed += CatalogChanged;
                await LoadDeckAsync();
            }
        }
        catch (OperationCanceledException) when (_lifetime.IsCancellationRequested) { }
        catch (Exception error)
        {
            Logger.LogWarning(error, "Unable to load the local catalog for Discover.");
            if (!_disposed) { _loadError = true; LoseAccess(); }
        }
        finally { if (!_disposed && !_hasAccess) _loading = false; }
    }

    protected override async Task OnAfterRenderAsync(bool firstRender)
    {
        if (_disposed) return;
        if (firstRender)
        {
            _gesture = new(Javascript);
            _reference = DotNetObjectReference.Create(this);
            _gestureInitialization = _gesture.InitializeAsync(_root, _reference, _lifetime.Token);
            await _gestureInitialization;
            if (!_disposed)
            {
                _gestureReady = true;
                StateHasChanged();
            }
        }
        if (_disposed || !_gestureReady || _loading || !_hasAccess || _syncStarted) return;
        _syncStarted = true;
        await RefreshFromNetworkAsync();
    }

    private async Task RefreshFromNetworkAsync()
    {
        try
        {
            // Check the identity once the invalidation listener is attached.
            var saved = await Local.ReadAsync(_lifetime.Token);
            if (_disposed || !_hasAccess) return;
            if (!saved.IsOfflineEligible || saved.DeviceId != _session.DeviceId)
            {
                LoseAccess();
                StateHasChanged();
                return;
            }
            if (await Wardrobe.SynchronizeAsync(_lifetime.Token) == SyncStatus.AuthenticationRequired && !_disposed)
            {
                LoseAccess();
                StateHasChanged();
            }
        }
        catch (OperationCanceledException) when (_lifetime.IsCancellationRequested) { }
        catch (Exception error)
        {
            Logger.LogWarning(error, "Unable to refresh Discover in the background.");
        }
    }

    private async Task LoadDeckAsync(DiscoverDeckKey? key = null, bool preserveVisibleCard = false, bool preview = true)
    {
        _build?.Cancel(); _build?.Dispose();
        _build = CancellationTokenSource.CreateLinkedTokenSource(_lifetime.Token);
        var generation = ++_generation;
        var catalog = Wardrobe.Local;
        key ??= DiscoverDeckKey.Create(catalog, _occasion, _reviewing);
        _deckKey = key;
        var canReuse = preview && _session.Turn == 0 && _session.Shown.Count == 0;
        var retained = preserveVisibleCard && Current is { } visible && CanKeepVisible(visible, catalog) ? visible : null;
        _cards = retained is null ? [] : [retained];
        _session.Bind(catalog.DeviceId); _loading = true;
        try
        {
            var batch = (canReuse ? DeckCache.Find(key) : null)
                ?? await DiscoverDeckBuilder.BuildAsync(catalog, _occasion, _session.Shown, _build.Token, _reviewing, _session.Turn, preview);
            if (preview && batch.IsPartial && batch.Cards.Count == 0)
                batch = await DiscoverDeckBuilder.BuildAsync(catalog, _occasion, _session.Shown, _build.Token, _reviewing, _session.Turn);
            if (_disposed || generation != _generation || Wardrobe.Local.DeviceId != catalog.DeviceId) return;
            if (canReuse) DeckCache.Store(key, batch);
            _cards = retained is null
                ? batch.Cards.ToList()
                : [retained, .. batch.Cards.Where(card => card.Key != retained.Key)];
            _partial = batch.IsPartial;
            StartPrefetch();
        }
        catch (OperationCanceledException) { }
        catch (Exception e) when (e is InvalidOperationException or ArgumentException)
        { if (!_disposed && generation == _generation) { _deckKey = null; _notice = "No se pudieron preparar las ideas. Prueba otra ocasión."; } }
        finally { if (!_disposed && generation == _generation) _loading = false; }
    }

    private bool CanKeepVisible(DiscoverCard card, LocalWardrobeState catalog)
    {
        var rated = catalog.OutfitPreferences.GetValueOrDefault(card.Key) is { IsDeleted: false, Value: not null };
        return rated == _reviewing && DiscoverDeckBuilder.CanRestoreCard(card, catalog);
    }

    private async void CatalogChanged()
    {
        try { await InvokeAsync(async () => {
            if (_disposed || !_hasAccess) return;
            if (Wardrobe.Local.DeviceId != _session.DeviceId || !Wardrobe.Local.IsOfflineEligible)
                LoseAccess();
            else if (!_busy)
            {
                var key = DiscoverDeckKey.Create(Wardrobe.Local, _occasion, _reviewing);
                if (_deckKey != key) await LoadDeckAsync(key, preserveVisibleCard: true);
            }
            if (_disposed) return;
            StateHasChanged();
        }); }
        catch (OperationCanceledException) when (_lifetime.IsCancellationRequested) { }
        catch (Exception error) { if (!_disposed) await DispatchExceptionAsync(error); }
    }

    [JSInvokable] public Task DiscoverInvalidated() => InvokeAsync(async () =>
    {
        if (_disposed || !_hasAccess) return;
        try { await Wardrobe.LoadAsync(_lifetime.Token); }
        catch (OperationCanceledException) when (_lifetime.IsCancellationRequested) { }
        catch (Exception error)
        {
            Logger.LogWarning(error, "Unable to verify local access to Discover.");
            if (!_disposed) { _loadError = true; LoseAccess(); StateHasChanged(); }
        }
    });

    private void LoseAccess()
    {
        _hasAccess = _loading = _helpOpen = false;
        _cards.Clear();
        _session.Bind(null);
        DeckCache.Clear();
        _lifetime.Cancel();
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
        if (!CanVote || Current is not { } card) return;
        _busy = true; _notice = null;
        try
        {
            if (value is { } reaction && _gesture is not null)
                await _gesture.DismissAsync(card.Key, reaction == OutfitPreferenceValue.Like, isSuperLike);
            if (_disposed || !_hasAccess || Current?.Key != card.Key || Wardrobe.Local.DeviceId != _session.DeviceId) return;
            var receipt = await Wardrobe.SetDiscoverPreferenceAsync(card.ItemIds, value, _lifetime.Token, isSuperLike);
            if (_disposed || !_hasAccess || Wardrobe.Local.DeviceId != _session.DeviceId) return;
            if (receipt is not null) { _session.LastVote = receipt; _session.LastCard = card; }
            _notice = "Valoración guardada en este dispositivo.";
            await AdvanceAsync(card);
        }
        catch (Exception e) when (e is InvalidOperationException or IOException or JSException)
        { if (!_disposed) _notice = e is InvalidOperationException ? e.Message : "No se guardó la valoración. Vuelve a intentarlo."; }
        catch (OperationCanceledException) when (_lifetime.IsCancellationRequested) { }
        finally
        {
            if (!_disposed)
            {
                try { if (_gesture is not null && Current?.Key == card.Key) await _gesture.RestoreAsync(card.Key); }
                finally { _busy = false; }
            }
        }
    }
    private async Task SkipAsync()
    {
        if (_busy || _loading || Current is not { } card) return;
        _notice = null;
        await AdvanceAsync(card);
    }

    private async Task AdvanceAsync(DiscoverCard card)
    {
        _session.Advance(card);
        _cards.Remove(card);
        if (_cards.Count == 0 && _partial) await LoadDeckAsync(preview: false);
        else StartPrefetch();
    }
    private async Task UndoAsync()
    {
        if (_busy || _loading || _session.LastVote is not { } receipt || _session.LastCard is not { } card) return;
        _busy = true;
        try
        {
            await Wardrobe.UndoDiscoverPreferenceAsync(receipt, _lifetime.Token);
            if (_disposed || !_hasAccess || Wardrobe.Local.DeviceId != _session.DeviceId) return;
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
        catch (OperationCanceledException) when (_lifetime.IsCancellationRequested) { }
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
        try
        {
            if (_gestureInitialization is not null) await _gestureInitialization;
            if (_gesture is not null) await _gesture.DisposeAsync();
        }
        finally { _reference?.Dispose(); _lifetime.Dispose(); }
    }
}
