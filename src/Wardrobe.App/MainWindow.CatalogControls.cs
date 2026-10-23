using System.Windows;
using System.Windows.Controls;

namespace Wardrobe.App;

public partial class MainWindow
{
    private void DetailContentLayout_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        // The user can widen the sidebar independently of the window.
        var stacked = e.NewSize.Width < 650;
        DetailPhotoColumn.Width = stacked ? new GridLength(1, GridUnitType.Star) : new GridLength(280);
        DetailPhotoGutter.Width = new GridLength(stacked ? 0 : 24);
        DetailBodyColumn.Width = stacked ? new GridLength(0) : new GridLength(1, GridUnitType.Star);
        Grid.SetColumnSpan(DetailPhotoPanel, stacked ? 3 : 1);
        Grid.SetRow(DetailBodyPanel, stacked ? 1 : 0);
        Grid.SetColumn(DetailBodyPanel, stacked ? 0 : 2);
        Grid.SetColumnSpan(DetailBodyPanel, stacked ? 3 : 1);
        DetailPhotoPanel.Margin = new Thickness(0, 0, 0, stacked ? 24 : 0);
        DetailFactsGrid.Columns = e.NewSize.Width < 400 ? 1 : 2;
        HeroPhotoButton.Height = stacked ? Math.Clamp(e.NewSize.Width * 1.25, 160, 350) : 350;
    }

    private void GalleryDensityChoice_Checked(object sender, RoutedEventArgs e)
    {
        if (GalleryDensityBox is not null && sender is RadioButton { Tag: GalleryDensity density } &&
            !Equals(GalleryDensityBox.SelectedValue, density)) GalleryDensityBox.SelectedValue = density;
    }

    private void GalleryDensity_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (GalleryDensitySmallButton is null || GalleryDensityMediumButton is null || GalleryDensityLargeButton is null) return;
        var density = GalleryDensityBox.SelectedValue is GalleryDensity selected ? selected : GalleryDensity.Medium;
        GalleryDensitySmallButton.IsChecked = density == GalleryDensity.Small;
        GalleryDensityMediumButton.IsChecked = density == GalleryDensity.Medium;
        GalleryDensityLargeButton.IsChecked = density == GalleryDensity.Large;
    }

    private void CatalogFilters_Click(object sender, RoutedEventArgs e)
    {
        if (_todayOpen) Home_Click(this, new RoutedEventArgs());
        if (CatalogFilterPanel.Visibility == Visibility.Visible)
        {
            UiMotion.Hide(CatalogFilterPanel, UiMotionKind.PanelReveal);
            return;
        }

        UiMotion.Show(CatalogFilterPanel, UiMotionKind.PanelReveal);
        SearchBox.Focus();
    }

    private void StatisticsNavigation_Click(object sender, RoutedEventArgs e) => OpenTodayStatistics();

    private void ManageNavigation_Click(object sender, RoutedEventArgs e)
    {
        if (!IsCatalogReady || _editorOpen || _editorBusy || _mediaBusy || PhotoOverlay.Visibility == Visibility.Visible) return;
        LeaveToday(); NavigateTo(DesktopSection.Settings);
        if (SettingsPreferencesHost.Content is null)
        {
            var preferences = new PreferencesView(new(_dataRoot));
            preferences.CloseRequested += (_, _) => Home_Click(this, new());
            preferences.Saved += value => _todayView?.ApplyPreferences(value);
            SettingsPreferencesHost.Content = preferences;
        }
        ShowNavigationPage(); RefreshSynchronizationState();
        SettingsSections.Focus();
    }
}
