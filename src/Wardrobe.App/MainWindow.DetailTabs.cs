using System.Windows;
namespace Wardrobe.App;
public partial class MainWindow
{
    private void GarmentDetailTab_Changed(object sender, RoutedEventArgs e) => UpdateGarmentDetailsTabs();
    private void UpdateGarmentDetailsTabs()
    {
        if (GarmentInformationContent is null || GarmentOutfitContent is null || GarmentPhotoActions is null) return;
        var info = GarmentInformationTab.IsChecked == true;
        GarmentInformationContent.Visibility = GarmentPhotoActions.Visibility = info ? Visibility.Visible : Visibility.Collapsed;
        GarmentOutfitContent.Visibility = info ? Visibility.Collapsed : Visibility.Visible;
        HeroPhotoButton.IsEnabled = info && _selectedItem?.Photos.Count > 0;
    }
}
