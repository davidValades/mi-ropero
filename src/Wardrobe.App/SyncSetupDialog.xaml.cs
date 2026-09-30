using System.Windows;

namespace Wardrobe.App;

public partial class SyncSetupDialog : Window
{
    public SyncSetupDialog()
    {
        InitializeComponent();
    }

    public void ShowPairingQr(Uri pairingUri)
    {
        ArgumentNullException.ThrowIfNull(pairingUri);
        SetupMessage.Text = "Escanea este QR temporal desde un dispositivo autorizado o ábrelo en el navegador seguro para continuar con Windows Hello.";
        PairingQrText.Text = pairingUri.AbsoluteUri;
    }
}
