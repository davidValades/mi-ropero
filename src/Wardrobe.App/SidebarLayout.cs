namespace Wardrobe.App;

public readonly record struct SidebarLayout(double Width, double GutterWidth, bool IsResizable)
{
    private const double CompactWidth = 64;
    private const double ExpandedGutterWidth = 18;
    private const double MinimumExpandedWidth = 160;
    private const double MaximumExpandedWidth = 720;

    public static SidebarLayout For(bool isCompact, double savedWidth) => isCompact
        ? new(CompactWidth, ExpandedGutterWidth, false)
        : new(Math.Clamp(savedWidth, MinimumExpandedWidth, MaximumExpandedWidth), ExpandedGutterWidth, true);
}
