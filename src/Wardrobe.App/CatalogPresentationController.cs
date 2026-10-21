using Wardrobe.Domain;

namespace Wardrobe.App;

public sealed record CatalogPresentationSnapshot(IReadOnlyList<ItemRow> Rows, ItemRow? SelectedRow);

/// <summary>
/// Separates cheap catalogue metadata filtering from bounded photo preparation.
/// </summary>
public sealed class CatalogPresentationController
{
    private readonly IReadOnlyList<ItemRow> _rows;
    private readonly Func<long> _activeGeneration;
    private readonly DesktopPerformanceProbe? _performanceProbe;

    public CatalogPresentationController(IReadOnlyList<ItemRow> rows, Func<long> activeGeneration,
        DesktopPerformanceProbe? performanceProbe = null)
    {
        _rows = rows ?? throw new ArgumentNullException(nameof(rows));
        _activeGeneration = activeGeneration ?? throw new ArgumentNullException(nameof(activeGeneration));
        _performanceProbe = performanceProbe;
    }

    public CatalogPresentationSnapshot Refresh(CatalogFilter filter, string? selectedId)
    {
        ArgumentNullException.ThrowIfNull(filter);
        var rows = _rows.Where(row => filter.Matches(row.Item)).ToArray();
        return new CatalogPresentationSnapshot(rows, rows.FirstOrDefault(row => row.Item.Id == selectedId) ?? rows.FirstOrDefault());
    }

    public async Task PresentVisiblePhotosAsync(IEnumerable<ItemRow> rows, long generation,
        CancellationToken cancellationToken, Action? afterEachPrepared = null)
    {
        foreach (var row in rows.DistinctBy(row => row.Item.Id))
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (generation != _activeGeneration()) return;
            if (row.PreviewPath is not null || row.Item.Photos.Count == 0) continue;

            var presentation = await row.PrepareThumbnailPresentationAsync().ConfigureAwait(true);
            cancellationToken.ThrowIfCancellationRequested();
            if (generation != _activeGeneration()) return;

            row.ApplyPhotoPresentation(presentation);
            _performanceProbe?.RecordThumbnailLoad();
            afterEachPrepared?.Invoke();
        }
    }
}
