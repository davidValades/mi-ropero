using System.IO;
using System.Windows.Controls;
using Wardrobe.App;

internal static partial class Program
{
    private static void SyncChecks(MainWindow main, string sandbox)
    {
        var connect = (Button)main.FindName("ConnectSyncButton");
        var state = (TextBlock)main.FindName("SyncStatusText");
        Require(connect.IsEnabled && state.Text.Contains("Sin configurar"), "Sync panel starts honestly without a configured account");

        ((ISyncSetupController)main).SimulateCancelledPairingForTest();
        Require(!File.Exists(Path.Combine(sandbox, "desktop-token.bin")), "Cancelled pairing persists no desktop token");
    }
}
