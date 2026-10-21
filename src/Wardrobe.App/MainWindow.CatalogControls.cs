using System.Windows;
using System.Windows.Controls;

namespace Wardrobe.App;

public partial class MainWindow
{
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
