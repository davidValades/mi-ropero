using Wardrobe.App;

internal static partial class Program
{
    private static void RunSidebarLayoutChecks()
    {
        var compact = SidebarLayout.For(isCompact: true, savedWidth: 680);
        Require(compact.Width == 64 && compact.GutterWidth == 18 && !compact.IsResizable,
            "Compact sidebar preserves a narrow icon rail without a drag handle");

        var expanded = SidebarLayout.For(isCompact: false, savedWidth: 680);
        Require(expanded.Width == 680 && expanded.GutterWidth == 18 && expanded.IsResizable,
            "Expanded sidebar preserves a deliberately chosen navigation width");
        Console.WriteLine("PASS: Desktop sidebar layout checks.");
    }
}
