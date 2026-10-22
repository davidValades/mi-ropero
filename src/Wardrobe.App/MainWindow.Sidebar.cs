using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls.Primitives;
using System.Windows.Controls;
using System.Windows.Automation;
using System.Windows.Media;

namespace Wardrobe.App;

public partial class MainWindow
{
    private const double DefaultSidebarWidth = 200;
    private const double MinimumSidebarWidth = 160;
    private const double MaximumSidebarWidth = 720;
    private string _sidebarPreferencesPath = "";
    private double _sidebarWidth = DefaultSidebarWidth;
    private bool _sidebarCollapsed;
    private DesktopSection? _sidebarModalSection;
    private bool _sidebarSyncConfigured;

    private void InitializeSidebar(string dataRoot)
    {
        _sidebarPreferencesPath = Path.Combine(dataRoot, "ui-preferences.json");
        try
        {
            if (File.Exists(_sidebarPreferencesPath))
            {
                var saved = JsonSerializer.Deserialize<SidebarPreferences>(File.ReadAllText(_sidebarPreferencesPath));
                if (saved is not null)
                {
                    _sidebarWidth = ClampSidebarWidth(saved.Width);
                    _sidebarCollapsed = saved.IsCollapsed;
                }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            // Preferences are optional. A malformed file must never block the wardrobe.
        }
        ApplySidebarState();
    }

    private void SidebarToggle_Click(object sender, RoutedEventArgs e)
    {
        if (!_sidebarCollapsed && SidebarColumn.ActualWidth >= MinimumSidebarWidth)
            _sidebarWidth = ClampSidebarWidth(SidebarColumn.ActualWidth);
        _sidebarCollapsed = !_sidebarCollapsed;
        ApplySidebarState();
        SaveSidebarPreferences();
        SidebarToggleButton.Focus();
    }

    private void HeaderLayout_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        // Use available content space, not window width: the rail is user-resizable.
        var stacked = e.NewSize.Width < 620;
        Grid.SetRow(HeaderActions, stacked ? 1 : 0);
        Grid.SetColumn(HeaderActions, stacked ? 0 : 1);
        Grid.SetColumnSpan(HeaderActions, stacked ? 2 : 1);
        Grid.SetColumnSpan(HeaderTitle, stacked ? 2 : 1);
        HeaderActions.HorizontalAlignment = stacked ? HorizontalAlignment.Left : HorizontalAlignment.Right;
        HeaderActions.Margin = new Thickness(0, stacked ? 12 : 0, 0, 0);
    }

    private void SidebarResizeHandle_DragCompleted(object sender, DragCompletedEventArgs e)
    {
        if (_sidebarCollapsed) return;
        _sidebarWidth = ClampSidebarWidth(SidebarColumn.ActualWidth);
        SidebarColumn.Width = new GridLength(_sidebarWidth);
        SaveSidebarPreferences();
    }

    private void ApplySidebarState()
    {
        var layout = SidebarLayout.For(_sidebarCollapsed, _sidebarWidth);
        SidebarPanel.Visibility = Visibility.Visible;
        SidebarColumn.Width = new GridLength(layout.Width);
        SidebarGutterColumn.Width = new GridLength(layout.GutterWidth);
        SidebarResizeHandle.Visibility = layout.IsResizable ? Visibility.Visible : Visibility.Collapsed;
        FrameworkElement revealed = _sidebarCollapsed ? CompactSidebarContent : ExpandedSidebarContent;
        FrameworkElement hidden = _sidebarCollapsed ? ExpandedSidebarContent : CompactSidebarContent;
        hidden.Visibility = Visibility.Collapsed;
        if (revealed.Visibility != Visibility.Visible) UiMotion.Show(revealed, UiMotionKind.PanelReveal);
        else revealed.Visibility = Visibility.Visible;
        SidebarBrandText.Visibility = _sidebarCollapsed ? Visibility.Collapsed : Visibility.Visible;
        SidebarToggleGlyph.Data = Geometry.Parse(_sidebarCollapsed ? "M7,4 L14,11 L7,18" : "M14,4 L7,11 L14,18");
        SidebarToggleButton.ToolTip = _sidebarCollapsed ? "Expandir panel lateral" : "Contraer panel lateral";
        System.Windows.Automation.AutomationProperties.SetName(SidebarToggleButton,
            _sidebarCollapsed ? "Expandir panel lateral" : "Contraer panel lateral");
    }

    private void UpdateSidebarSelection(DesktopSection section)
    {
        section = _sidebarModalSection ?? section;
        foreach (var (destination, expanded, compact) in new[]
        {
            (DesktopSection.Today, TodayButton, CompactTodayButton),
            (DesktopSection.Wardrobe, SideNavArmarioButton, CompactWardrobeButton),
            (DesktopSection.Outfits, DashboardButton, CompactOutfitsButton),
            (DesktopSection.Statistics, SideNavStatisticsButton, CompactStatisticsButton),
            (DesktopSection.Settings, SettingsNavigationButton, CompactSettingsButton)
        })
        {
            var selected = destination == section;
            foreach (var button in new[] { expanded, compact })
            {
                Selector.SetIsSelected(button, selected);
                AutomationProperties.SetItemStatus(button, selected ? "Sección actual" : "");
            }
        }
    }

    private void ShowSidebarModalSection(DesktopSection section)
    {
        _sidebarModalSection = section;
        UpdateSidebarSelection(section);
    }

    private void SidebarSync_Click(object sender, RoutedEventArgs e)
    {
        ManageNavigation_Click(sender, e);
        if (_settingsOpen && !_editorOpen && PhotoOverlay.Visibility != Visibility.Visible)
            SettingsSections.SelectedIndex = 2;
    }

    private void UpdateSidebarSyncSummary(int pending, bool isConfigured)
    {
        _sidebarSyncConfigured = isConfigured;
        SidebarSyncLabel.Text = _synchronizationBusy ? "Sincronizando…"
            : pending == 1 ? "1 cambio pendiente"
            : pending > 1 ? $"{pending} cambios pendientes"
            : isConfigured ? "Sin cambios pendientes" : "Solo en este equipo";
        SidebarSyncDot.Fill = pending > 0 ? new SolidColorBrush(Color.FromRgb(166, 106, 44))
            : (Brush)FindResource(isConfigured ? "AccentBrush" : "MutedBrush");
        SidebarSyncButton.ToolTip = $"Abrir sincronización · {SidebarSyncLabel.Text}\n{SyncStatusText.Text}";
    }

    private void RefreshSidebarPendingChanges()
    {
        try
        {
            var pending = _store.GetPendingSyncOperations().Count;
            SyncPendingText.Text = pending == 1 ? "1 cambio pendiente" : $"{pending} cambios pendientes";
            UpdateSidebarSyncSummary(pending, _sidebarSyncConfigured);
        }
        catch (Exception exception) when (exception is Microsoft.Data.Sqlite.SqliteException or IOException or UnauthorizedAccessException)
        {
            // A presentation refresh must not misreport a successful garment save as failed.
            SidebarSyncLabel.Text = "Revisar sincronización";
            SidebarSyncButton.ToolTip = "No se pudo leer la cola local. Abre los ajustes de sincronización para revisarla.";
        }
    }

    private void SaveSidebarPreferences()
    {
        if (string.IsNullOrWhiteSpace(_sidebarPreferencesPath)) return;
        try
        {
            var temporary = _sidebarPreferencesPath + ".tmp";
            File.WriteAllText(temporary, JsonSerializer.Serialize(new SidebarPreferences(_sidebarCollapsed, _sidebarWidth)));
            File.Move(temporary, _sidebarPreferencesPath, true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // A layout preference is never important enough to interrupt catalog use.
        }
    }

    private static double ClampSidebarWidth(double width) => Math.Clamp(width, MinimumSidebarWidth, MaximumSidebarWidth);

    private sealed record SidebarPreferences(bool IsCollapsed, double Width);
}
