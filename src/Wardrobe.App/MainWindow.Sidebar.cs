using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls.Primitives;

namespace Wardrobe.App;

public partial class MainWindow
{
    private const double DefaultSidebarWidth = 200;
    private const double MinimumSidebarWidth = 160;
    private const double MaximumSidebarWidth = 720;
    private string _sidebarPreferencesPath = "";
    private double _sidebarWidth = DefaultSidebarWidth;
    private bool _sidebarCollapsed;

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
        SidebarToggleButton.Content = _sidebarCollapsed ? "›" : "‹";
        SidebarToggleButton.ToolTip = _sidebarCollapsed ? "Expandir panel lateral" : "Contraer panel lateral";
        System.Windows.Automation.AutomationProperties.SetName(SidebarToggleButton,
            _sidebarCollapsed ? "Expandir panel lateral" : "Contraer panel lateral");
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
