using System.Windows;
namespace Wardrobe.App;
public partial class MainWindow
{
    private void GarmentDetailTab_Changed(object sender, RoutedEventArgs e) => UpdateGarmentDetailsTabs();
    private void UpdateGarmentDetailsTabs()
    {
        if (GarmentInformationContent is null || GarmentOutfitContent is null || GarmentActivityContent is null || GarmentPhotoActions is null) return;
        var info = GarmentInformationTab.IsChecked == true;
        var outfit = GarmentOutfitTab.IsChecked == true;
        GarmentInformationContent.Visibility = GarmentPhotoActions.Visibility = info ? Visibility.Visible : Visibility.Collapsed;
        GarmentOutfitContent.Visibility = outfit ? Visibility.Visible : Visibility.Collapsed;
        GarmentActivityContent.Visibility = !info && !outfit ? Visibility.Visible : Visibility.Collapsed;
        HeroPhotoButton.IsEnabled = info && PhotoGallery.ItemsSource is System.Collections.Generic.IReadOnlyList<PhotoCard> { Count: > 0 };
        if (outfit && _detailsOpen && _paletteNeedsRefresh) RefreshPalette();
    }
}
