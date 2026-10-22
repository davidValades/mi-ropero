using System.Windows;
using System.Windows.Controls;
using System.Windows.Automation;

namespace Wardrobe.App;

public partial class MainWindow
{
    private HashSet<string> _favoriteIds = [];
    private bool _favoritesOnly;

    private void FavoriteItems_Click(object sender, RoutedEventArgs e)
    {
        LeaveToday();
        NavigateTo(DesktopSection.Wardrobe);
        _family = null; _favoritesOnly = true; _familyHome = false; _detailsOpen = false;
        ClearFilters_Click(sender, e);
        RefreshFamilies(); ShowNavigationPage();
    }

    private void FavoriteCard_Click(object sender, RoutedEventArgs e)
    {
        e.Handled = true;
        if (sender is Button { Tag: string id }) ToggleItemFavorite(id);
    }

    private void ItemFavorite_Click(object sender, RoutedEventArgs e)
    {
        if (_selectedItem is not null) ToggleItemFavorite(_selectedItem.Id);
    }

    private void ToggleItemFavorite(string id)
    {
        try
        {
            var favorite = !_favoriteIds.Contains(id);
            _store.SetItemFavorite(id, favorite);
            if (favorite) _favoriteIds.Add(id); else _favoriteIds.Remove(id);
            var row = _allRows.FirstOrDefault(r => r.Item.Id == id);
            if (row is not null) row.IsFavorite = favorite;
            if (_favoritesOnly) ApplyFilters();
            UpdateFavoriteDetail();
            FavoriteItemsButton.Content = $"☆  Mis favoritas · {_favoriteIds.Count}";
            NavigationStatus.Text = favorite ? "Prenda guardada en favoritas." : "Prenda quitada de favoritas.";
            RefreshSidebarPendingChanges();
        }
        catch (Exception ex) when (ex is InvalidOperationException or Microsoft.Data.Sqlite.SqliteException)
        { NavigationStatus.Text = "No se pudo actualizar el favorito: " + ex.Message; }
    }

    private void UpdateFavoriteDetail()
    {
        var favorite = _selectedItem is not null && _favoriteIds.Contains(_selectedItem.Id);
        ItemFavoriteButton.Content = favorite ? "★  En mis favoritas" : "☆  Guardar en favoritas";
        AutomationProperties.SetName(ItemFavoriteButton, favorite ? "Quitar prenda de favoritas" : "Guardar prenda en favoritas");
    }
}
