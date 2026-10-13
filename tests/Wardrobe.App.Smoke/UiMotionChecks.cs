using System.Windows;
using System.Windows.Controls;
using Wardrobe.App;

internal static partial class Program
{
    private static void RunUiMotionChecks()
    {
        var app = new Wardrobe.App.App { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        app.InitializeComponent();
        try
        {
            var surface = new Border { Opacity = 0, Visibility = Visibility.Collapsed };

            UiMotion.Show(surface, UiMotionKind.PanelReveal);

            Require(surface.Visibility == Visibility.Visible,
                "Panel motion makes a hidden surface available immediately");
            Require(Enum.GetValues<UiMotionKind>().OrderBy(kind => kind).SequenceEqual(new[]
            {
                UiMotionKind.PanelReveal, UiMotionKind.Modal, UiMotionKind.Card, UiMotionKind.ContentSwap
            }.OrderBy(kind => kind)),
                "Desktop motion exposes only the approved transition kinds");
            Console.WriteLine("PASS: Native desktop motion checks.");
        }
        finally { app.Shutdown(); }
    }
}
