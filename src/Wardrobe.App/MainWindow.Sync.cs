using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Windows;
using Wardrobe.DesktopSync;

namespace Wardrobe.App;

public sealed record PairingResult(Guid DeviceId, string DeviceToken, DateTimeOffset ExpiresAtUtc, string State);

public interface ISyncSetupController
{
    void SimulateCancelledPairingForTest();
}

public partial class MainWindow : ISyncSetupController
{
    private ProtectedDesktopTokenStore? _desktopTokenStore;
    private Uri? _pairingEndpoint;
    private Uri? _apiBaseAddress;
    private HttpClient? _syncHttpClient;
    private DesktopSyncCoordinator? _desktopSyncCoordinator;
    private InitialMigrationService? _initialMigrationService;
    private bool _synchronizationBusy;

    private void InitializeSynchronization()
    {
        if (_sessionSecureRoot is not null)
        {
            _desktopTokenStore = new ProtectedDesktopTokenStore(Path.Combine(_sessionSecureRoot, "desktop-token.bin"));
            RefreshSynchronizationState();
            return; // Explicit offline session has no inherited API or credential configuration.
        }
        var secureRoot = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "MiRopero");
        _desktopTokenStore = new ProtectedDesktopTokenStore(Path.Combine(secureRoot, "desktop-token.bin"));
        try
        {
            _apiBaseAddress = DesktopApiSettings.ResolveBaseAddress(Environment.GetEnvironmentVariable("WARDROBE_API_BASE_URL"));
            _pairingEndpoint = DesktopApiSettings.PairingPage(_apiBaseAddress);
            _syncHttpClient = new HttpClient { BaseAddress = _apiBaseAddress, Timeout = TimeSpan.FromMinutes(2) };
            if (_desktopTokenStore.TryRead() is { } credential)
                ConfigureCloudSynchronization(credential);
        }
        catch (InvalidOperationException)
        {
            SyncStatusText.Text = "Sin configurar · revisa la dirección segura del servicio.";
        }
        RefreshSynchronizationState();
    }

    private void ConfigureCloudSynchronization(DesktopDeviceCredential credential)
    {
        if (_syncHttpClient is null) throw new InvalidOperationException("La dirección de sincronización no está configurada.");
        _store.BindSyncDevice(credential.DeviceId);
        var cloud = new CloudWardrobeClient(_syncHttpClient, credential.DeviceToken);
        _desktopSyncCoordinator = new DesktopSyncCoordinator(
            _store,
            cloud,
            new LocalPhotoProvider(_photosRoot),
            new RemoteChangeApplier(_store),
            TimeProvider.System);
        _initialMigrationService = new InitialMigrationService(
            _store,
            _photosRoot,
            Path.Combine(_dataRoot, "backups"),
            _desktopSyncCoordinator,
            cloud,
            TimeProvider.System);
    }

    public async Task<PairingResult> PairDesktopAsync(CancellationToken cancellationToken)
    {
        if (_pairingEndpoint is null || _desktopTokenStore is null)
            throw new InvalidOperationException("La conexión privada todavía no está configurada.");

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(TimeSpan.FromMinutes(10));
        var state = Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
        using var listener = new LoopbackPairingListener(_pairingEndpoint.GetLeftPart(UriPartial.Authority));
        var redirectUri = listener.CreateLoopbackUri(state);
        var pairingUri = BuildPairingUri(_pairingEndpoint, redirectUri, state);
        Process.Start(new ProcessStartInfo(pairingUri.AbsoluteUri) { UseShellExecute = true });
        var callback = await listener.WaitForCompletionAsync(timeout.Token);
        if (!CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(state), Encoding.UTF8.GetBytes(callback.State)))
            throw new UnauthorizedAccessException("La respuesta de emparejamiento no coincide.");

        var result = new PairingResult(callback.DeviceId, callback.DeviceToken, callback.ExpiresAtUtc, callback.State);
        _desktopTokenStore.Save(result);
        ConfigureCloudSynchronization(new DesktopDeviceCredential(result.DeviceId, result.DeviceToken, result.ExpiresAtUtc));
        RefreshSynchronizationState();
        return result;
    }

    public async Task<DesktopSyncResult> SyncNowAsync(CancellationToken cancellationToken)
    {
        if (_desktopSyncCoordinator is null || _desktopTokenStore?.TryRead() is null)
            throw new InvalidOperationException("Conecta esta copia con una cuenta privada antes de sincronizar.");

        var result = await _desktopSyncCoordinator.SynchronizeAsync(cancellationToken);
        RefreshSynchronizationState(result);
        return result;
    }

    private async void ConnectSync_Click(object sender, RoutedEventArgs e)
    {
        if (!IsManaging || _synchronizationBusy) return;
        _synchronizationBusy = true;
        RefreshSynchronizationState();
        try
        {
            SyncStatusText.Text = "Esperando el código de tu móvil en el navegador…";
            await PairDesktopAsync(CancellationToken.None);
            SyncStatusText.Text = "Dispositivo conectado. Puedes sincronizar cuando quieras.";
        }
        catch (OperationCanceledException)
        {
            SyncStatusText.Text = "Emparejamiento cancelado. No se ha guardado ninguna credencial.";
        }
        catch (Exception exception) when (exception is UnauthorizedAccessException or InvalidOperationException or IOException or HttpRequestException or System.ComponentModel.Win32Exception or CryptographicException)
        {
            SyncStatusText.Text = "No se pudo completar el emparejamiento. No se ha guardado ninguna credencial.";
        }
        finally
        {
            _synchronizationBusy = false;
            RefreshSynchronizationState();
        }
    }

    private async void SyncNow_Click(object sender, RoutedEventArgs e)
    {
        if (_synchronizationBusy) return;
        _synchronizationBusy = true;
        RefreshSynchronizationState();
        try
        {
            SyncStatusText.Text = "Sincronizando cambios pendientes…";
            var result = await SyncNowAsync(CancellationToken.None);
            SyncStatusText.Text = result.RecoverableErrors.Count == 0
                ? "Sincronizado correctamente."
                : "Hay cambios que necesitan revisión antes de sincronizarse.";
        }
        catch (DesktopPhotoReviewRequiredException exception)
        {
            SyncStatusText.Text = exception.Message;
        }
        catch (Exception exception) when (exception is DesktopSyncApiException or HttpRequestException or IOException or InvalidOperationException or OperationCanceledException)
        {
            SyncStatusText.Text = "No se pudo sincronizar. Tus cambios locales siguen guardados para reintentarlo.";
        }
        finally
        {
            _synchronizationBusy = false;
            RefreshSynchronizationState();
        }
    }

    private async void StartMigration_Click(object sender, RoutedEventArgs e)
    {
        if (_initialMigrationService is null || _synchronizationBusy) return;
        _synchronizationBusy = true;
        RefreshSynchronizationState();
        try
        {
            StartMigrationButton.IsEnabled = false;
            SyncStatusText.Text = "Comprobando prendas y fotos. Todavía no se ha enviado nada…";
            var preview = await _initialMigrationService.PrepareAsync(CancellationToken.None);
            var decision = MessageBox.Show(
                this,
                $"Se enviarán {preview.GarmentCount} prendas y {preview.PhotoCount} fotos de estudio a tu armario privado. Las originales no se subirán: permanecerán en el ordenador y en la copia ZIP local. Si falta una retocada, la migración se detendrá.\n\n¿Quieres iniciar ahora la migración?",
                "Revisar migración inicial",
                MessageBoxButton.YesNo,
                MessageBoxImage.Warning,
                MessageBoxResult.No);
            if (decision != MessageBoxResult.Yes)
            {
                SyncStatusText.Text = "Migración cancelada. No se ha enviado ningún dato.";
                return;
            }

            SyncStatusText.Text = "Creando la copia local y enviando el armario…";
            var progress = new Progress<MigrationProgress>(update =>
                SyncStatusText.Text = $"{update.Stage} · {update.Completed}/{update.Total} · {update.BytesProcessed / (1024d * 1024d):F1} MB");
            var report = await _initialMigrationService.MigrateAsync(progress, CancellationToken.None);
            SyncStatusText.Text = report.Verified
                ? "Migración verificada. La copia local original se conserva intacta."
                : "La migración necesita revisión.";
        }
        catch (DesktopPhotoReviewRequiredException exception)
        {
            SyncStatusText.Text = exception.Message;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or InvalidOperationException or DesktopSyncApiException or HttpRequestException or OperationCanceledException)
        {
            SyncStatusText.Text = exception is DesktopSyncApiException
                ? "El servidor no pudo completar el envío. Los datos locales siguen guardados para reintentar; revisa el servicio de almacenamiento."
                : "La migración se interrumpió. El armario y sus fotos locales se conservan; puedes reintentar sin duplicar la cola.";
        }
        finally
        {
            _synchronizationBusy = false;
            RefreshSynchronizationState();
        }
    }

    private void RestoreConflict_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement { Tag: long revision }) return;
        if (_store.RestoreSyncConflict(revision))
            SyncStatusText.Text = "La versión seleccionada se ha recuperado como un nuevo cambio local.";
        RefreshSynchronizationState();
    }

    private void RefreshSynchronizationState(DesktopSyncResult? lastResult = null)
    {
        if (SyncStatusText is null) return;
        var state = _store.GetLocalSyncState();
        var pendingOperations = _store.GetPendingSyncOperations();
        var pending = pendingOperations.Count;
        if (_settingsOpen) RenderPendingChanges(pendingOperations);
        var isConfigured = _pairingEndpoint is not null &&
            _desktopSyncCoordinator is not null && _desktopTokenStore?.TryRead() is not null;
        if (!isConfigured && string.IsNullOrWhiteSpace(SyncStatusText.Text))
            SyncStatusText.Text = "Sin configurar · tu armario sigue siendo local.";
        SyncPendingText.Text = pending == 1 ? "1 cambio pendiente" : $"{pending} cambios pendientes";
        ConnectSyncButton.IsEnabled = !_synchronizationBusy;
        SyncNowButton.IsEnabled = isConfigured && !_synchronizationBusy;
        StartMigrationButton.IsEnabled = isConfigured && !state.MigrationCompleted && !_synchronizationBusy;
        SyncConflictsList.ItemsSource = _store.GetSyncConflicts()
            .Select(conflict => new SyncConflictRow(conflict.ServerRevision,
                $"Versión reemplazada de {conflict.EntityId} · revisión {conflict.ServerRevision}"))
            .ToArray();
        if (lastResult is not null && lastResult.LastSuccessfulSyncAtUtc is not null)
            SyncPendingText.Text += " · última sincronización correcta";
        UpdateSidebarSyncSummary(pending, isConfigured);
    }

    void ISyncSetupController.SimulateCancelledPairingForTest()
    {
        SyncStatusText.Text = "Emparejamiento cancelado. No se ha guardado ninguna credencial.";
        RefreshSynchronizationState();
    }

    private static Uri BuildPairingUri(Uri endpoint, Uri redirectUri, string state)
    {
        var builder = new UriBuilder(endpoint);
        var query = builder.Query.TrimStart('?');
        var additions = $"redirect_uri={Uri.EscapeDataString(redirectUri.AbsoluteUri)}&state={Uri.EscapeDataString(state)}";
        builder.Query = string.IsNullOrWhiteSpace(query) ? additions : query + "&" + additions;
        return builder.Uri;
    }

    private sealed record SyncConflictRow(long ServerRevision, string Label);
}
