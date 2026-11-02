using System.Collections.Concurrent;
using System.Diagnostics;
using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Wardrobe.Api.Storage;
using Wardrobe.Contracts;
using Wardrobe.Domain;

namespace Wardrobe.Web.Tests;

internal sealed class PublishedPwaHost : IAsyncDisposable
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    private static int _publishInvocationCount;
    private static readonly Lazy<Task<IReadOnlyDictionary<string, byte[]>>> PublishedFiles =
        new(BuildPublishedFilesAsync, LazyThreadSafetyMode.ExecutionAndPublication);
    internal static int PublishInvocationCount => Volatile.Read(ref _publishInvocationCount);
    internal string PublishedDirectory => Path.Combine(_temporaryRoot, "published");
    private readonly string _temporaryRoot;
    private readonly Process _process;
    private readonly ConcurrentQueue<string> _serverLog;
    private bool _processStopped;

    private PublishedPwaHost(string temporaryRoot, Process process, ConcurrentQueue<string> serverLog, string url, string sessionToken, Guid deviceId)
    {
        _temporaryRoot = temporaryRoot;
        _process = process;
        _serverLog = serverLog;
        Url = url;
        SessionToken = sessionToken;
        DeviceId = deviceId;
    }

    public string Url { get; }
    public string SessionToken { get; }
    public Guid DeviceId { get; }
    public Guid SecondDeviceId => Guid.Parse("cccccccc-cccc-cccc-cccc-cccccccccccc");
    public string SecondSessionToken => "test-second-session-only-token";
    public string ServerDiagnostics => string.Join(Environment.NewLine, _serverLog);

    internal async Task EnableTestPasswordAsync(string password)
    {
        var options = new DbContextOptionsBuilder<WardrobeDbContext>()
            .UseSqlite($"Data Source={Path.Combine(_temporaryRoot, "wardrobe-test.db")}").Options;
        await using var db = new WardrobeDbContext(options);
        var access = await db.PasswordAccess.SingleAsync();
        access.PasswordHash = new Wardrobe.Api.Identity.RecoveryCodeHasher(1000).Hash(password);
        await db.SaveChangesAsync();
    }

    public static async Task<PublishedPwaHost> StartAsync(Dictionary<string, GarmentStyleProfile>? profiles = null,
        Func<PublishedPwaHost, Task>? checkHealth = null, Func<string, Task>? deleteTemporaryRoot = null)
    {
        var root = Path.Combine(Path.GetTempPath(), "wardrobe-pwa-test-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        PublishedPwaHost? host = null;
        try
        {
            var publishRoot = Path.Combine(root, "published");
            var databasePath = Path.Combine(root, "wardrobe-test.db");
            var blobRoot = Path.Combine(root, "blobs");
            await PublishAsync(publishRoot);

            var ownerId = Guid.Parse("aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa");
            var deviceId = Guid.Parse("bbbbbbbb-bbbb-bbbb-bbbb-bbbbbbbbbbbb");
            const string sessionToken = "test-session-only-token";
            await SeedAsync(databasePath, blobRoot, ownerId, deviceId, sessionToken, profiles);

            var port = ReservePort();
            var url = $"http://127.0.0.1:{port}";
            var serverLog = new ConcurrentQueue<string>();
            var process = StartPublishedProcess(publishRoot, databasePath, blobRoot, url, serverLog);
            host = new PublishedPwaHost(root, process, serverLog, url, sessionToken, deviceId);
            await (checkHealth?.Invoke(host) ?? host.WaitForHealthAsync());
            return host;
        }
        catch (Exception startupError)
        {
            var processStopped = host is null;
            if (host is not null)
            {
                try
                {
                    await host.StopProcessAsync();
                    processStopped = true;
                }
                catch (Exception cleanupError)
                {
                    startupError.Data["ProcessCleanupError"] = cleanupError;
                }
                startupError.Data["ServerDiagnostics"] = host.ServerDiagnostics;
            }
            if (processStopped)
            {
                try
                {
                    await (deleteTemporaryRoot?.Invoke(root) ?? DeleteTemporaryRootAsync(root));
                }
                catch (Exception cleanupError)
                {
                    startupError.Data["TemporaryRootCleanupError"] = cleanupError;
                }
            }
            startupError.Data["TemporaryRoot"] = root;
            throw;
        }
    }

    public async ValueTask DisposeAsync()
    {
        await StopProcessAsync();
        await DeleteTemporaryRootAsync(_temporaryRoot);
    }

    private async Task StopProcessAsync(TimeSpan? timeout = null)
    {
        if (_processStopped)
            return;
        if (!_process.HasExited)
        {
            try
            {
                _process.Kill(entireProcessTree: true);
            }
            catch (InvalidOperationException) when (_process.HasExited)
            {
                // The child exited between the liveness check and termination.
            }
        }
        // Waiting also drains the asynchronous stdout/stderr readers.
        using var cleanupDeadline = new CancellationTokenSource(timeout ?? TimeSpan.FromSeconds(5));
        try
        {
            await _process.WaitForExitAsync(cleanupDeadline.Token);
        }
        catch (OperationCanceledException error) when (cleanupDeadline.IsCancellationRequested)
        {
            if (_process.HasExited)
            {
                // Close our readers even if a surviving descendant still holds
                // the inherited pipe. Preserve the directory on this failure.
                _process.Dispose();
                _processStopped = true;
            }
            throw new TimeoutException("El proceso de prueba no completó su cierre dentro del tiempo límite.", error);
        }
        _process.Dispose();
        _processStopped = true;
    }

    private static async Task PublishAsync(string publishRoot)
    {
        // One fresh compilation per test process, not per browser scenario.
        // Only immutable bytes are shared; every host owns its files and data.
        var files = await PublishedFiles.Value;
        foreach (var (relativePath, bytes) in files)
        {
            var target = Path.Combine(publishRoot, relativePath);
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            await File.WriteAllBytesAsync(target, bytes);
        }
    }

    private static async Task<IReadOnlyDictionary<string, byte[]>> BuildPublishedFilesAsync()
    {
        var root = Path.Combine(Path.GetTempPath(), "wardrobe-pwa-build-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            await PublishUncachedAsync(root);
            var files = new Dictionary<string, byte[]>(StringComparer.Ordinal);
            foreach (var path in Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories))
                files.Add(Path.GetRelativePath(root, path), await File.ReadAllBytesAsync(path));
            return files;
        }
        finally
        {
            await DeleteTemporaryRootAsync(root);
        }
    }

    private static async Task PublishUncachedAsync(string publishRoot)
    {
        Interlocked.Increment(ref _publishInvocationCount);
        var repositoryRoot = FindRepositoryRoot();
        using var publish = new Process
        {
            StartInfo = new ProcessStartInfo("dotnet")
            {
                WorkingDirectory = repositoryRoot,
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true
            }
        };
        publish.StartInfo.ArgumentList.Add("publish");
        publish.StartInfo.ArgumentList.Add(Path.Combine(repositoryRoot, "src", "Wardrobe.Api", "Wardrobe.Api.csproj"));
        publish.StartInfo.ArgumentList.Add("--no-restore");
        // A reused MSBuild worker can retain the redirected pipes after publish
        // exits. Keep this disposable nested build self-contained so ReadToEnd
        // observes EOF instead of waiting for a background worker to expire.
        publish.StartInfo.ArgumentList.Add("-nr:false");
        publish.StartInfo.ArgumentList.Add("-m:1");
        publish.StartInfo.Environment["MSBUILDDISABLENODEREUSE"] = "1";
        publish.StartInfo.ArgumentList.Add("--configuration");
        publish.StartInfo.ArgumentList.Add("Release");
        publish.StartInfo.ArgumentList.Add("--output");
        publish.StartInfo.ArgumentList.Add(publishRoot);
        publish.Start();
        // Drain both pipes ourselves: inheriting the test runner's captured
        // output can leave the nested build waiting for that runner to drain it.
        var standardOutput = publish.StandardOutput.ReadToEndAsync();
        var standardError = publish.StandardError.ReadToEndAsync();
        await publish.WaitForExitAsync();
        var diagnostics = (await standardOutput) + Environment.NewLine + (await standardError);
        if (publish.ExitCode != 0)
            throw new InvalidOperationException($"No se pudo publicar la PWA de prueba (código de salida {publish.ExitCode}).{Environment.NewLine}{diagnostics}");
    }

    private static async Task SeedAsync(string databasePath, string blobRoot, Guid ownerId, Guid deviceId, string sessionToken,
        Dictionary<string, GarmentStyleProfile>? profiles)
    {
        var options = new DbContextOptionsBuilder<WardrobeDbContext>()
            .UseSqlite($"Data Source={databasePath}")
            .Options;
        try
        {
            await using var db = new WardrobeDbContext(options);
            await db.Database.EnsureCreatedAsync();

            var image = Convert.FromBase64String("iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mP8/x8AAusB9Y9W0N0AAAAASUVORK5CYII=");
            var sha256 = Convert.ToHexString(SHA256.HashData(image)).ToLowerInvariant();
            await using (var source = new MemoryStream(image, writable: false))
                await new FileSystemBlobStore(blobRoot).PutIfAbsentAsync(ownerId, sha256, "image/png", source, CancellationToken.None);

            var now = DateTimeOffset.UtcNow;
            db.Owners.Add(new OwnerEntity { Id = ownerId, SingletonKey = 1, CreatedAtUtc = now });
            db.Devices.Add(new DeviceEntity { Id = deviceId, OwnerId = ownerId, Name = "iPhone de prueba", CreatedAtUtc = now });
            db.Devices.Add(new DeviceEntity { Id = Guid.Parse("cccccccc-cccc-cccc-cccc-cccccccccccc"), OwnerId = ownerId, Name = "Windows de prueba", CreatedAtUtc = now });
            db.Sessions.Add(new SessionEntity
            {
                Id = Guid.NewGuid(),
                OwnerId = ownerId,
                DeviceId = deviceId,
                TokenHash = HashToken(sessionToken),
                ExpiresAtUtc = now.AddHours(1)
            });
            db.MediaObjects.Add(new MediaObjectEntity { OwnerId = ownerId, Sha256 = sha256, ContentType = "image/png", Bytes = image.Length, CreatedAtUtc = now });
            db.Sessions.Add(new SessionEntity { Id = Guid.NewGuid(), OwnerId = ownerId,
                DeviceId = Guid.Parse("cccccccc-cccc-cccc-cccc-cccccccccccc"),
                TokenHash = HashToken("test-second-session-only-token"), ExpiresAtUtc = now.AddHours(1) });

            var garments = LoadFixtureGarments(sha256, image.Length).Select(garment => profiles is not null && profiles.TryGetValue(garment.Id, out var profile)
                ? garment with { StyleProfile = profile } : garment).ToArray();
            for (var index = 0; index < garments.Length; index++)
            {
                var garment = garments[index];
                db.EntityStates.Add(new EntityStateEntity
                {
                    OwnerId = ownerId, EntityKind = SyncEntityKind.Garment, EntityId = garment.Id,
                    Version = 1, IsDeleted = false, LastServerRevision = index + 1,
                    ClientChangedAtUtc = now, PayloadJson = JsonSerializer.Serialize(garment, Json)
                });
                db.SyncRevisions.Add(new SyncRevisionEntity
                {
                    Revision = index + 1,
                    OwnerId = ownerId,
                    OperationId = Guid.NewGuid(),
                    EntityKind = SyncEntityKind.Garment,
                    EntityId = garment.Id,
                    Kind = SyncOperationKind.Upsert,
                    EntityVersion = 1,
                    AcceptedAtUtc = now,
                    PayloadJson = JsonSerializer.Serialize(garment, Json)
                });
            }

            await db.SaveChangesAsync();
        }
        finally
        {
            SqliteConnection.ClearAllPools();
        }
    }

    private static IReadOnlyList<GarmentSnapshot> LoadFixtureGarments(string sha256, int imageBytes)
    {
        using var fixture = JsonDocument.Parse(File.ReadAllText(Path.Combine(FindRepositoryRoot(), "tests", "Wardrobe.Web.Tests", "fixtures", "wardrobe.json")));
        return fixture.RootElement.GetProperty("garments").EnumerateArray().Select(element =>
        {
            var id = element.GetProperty("id").GetString()!;
            var category = element.GetProperty("category").GetString()!;
            var brand = element.GetProperty("brand").GetString();
            var model = element.GetProperty("model").GetString();
            var color = (ColorFamily)element.GetProperty("primaryColor").GetInt32();
            return new GarmentSnapshot(
                id, category, null, brand, model, "L", "Algodón", null, color.ToString(), color, null,
                "Todo el año", "Prueba", null, 2026, Condition.New, Availability.Available,
                SleeveLength.Unknown, null, false, null, 1,
                element.TryGetProperty("withoutPhoto", out var withoutPhoto) && withoutPhoto.GetBoolean()
                    ? []
                    : [new PhotoSnapshot($"{id}/front.png", PhotoRole.Front, "front.png", $"original/{id}/front.png", sha256, imageBytes, "image/png")],
                element.TryGetProperty("styleProfile", out var style) ? (GarmentStyleProfile)style.GetInt32() : GarmentStyleProfile.Casual);
        }).ToArray();
    }

    private static Process StartPublishedProcess(
        string publishRoot,
        string databasePath,
        string blobRoot,
        string url,
        ConcurrentQueue<string> serverLog)
    {
        var process = new Process
        {
            StartInfo = new ProcessStartInfo("dotnet")
            {
                WorkingDirectory = publishRoot,
                RedirectStandardError = true,
                RedirectStandardOutput = true,
                UseShellExecute = false
            }
        };
        process.StartInfo.ArgumentList.Add("Wardrobe.Api.dll");
        process.StartInfo.Environment["ASPNETCORE_URLS"] = url;
        process.StartInfo.Environment["ASPNETCORE_ENVIRONMENT"] = "Production";
        process.StartInfo.Environment["ConnectionStrings__Wardrobe"] = $"Data Source={databasePath}";
        process.StartInfo.Environment["Database__Provider"] = "Sqlite";
        process.StartInfo.Environment["Passkeys__Domain"] = "127.0.0.1";
        process.StartInfo.Environment["Passkeys__Origin"] = url;
        process.StartInfo.Environment["Security__BootstrapTokenHash"] = "v1$1000$MDEyMzQ1Njc4OUFCQ0RFRg==$x5cSGOQ2bUZmNNz6MEQTAzYPiO4EIDxM8kYq7mRDImA=";
        process.StartInfo.Environment["Storage__Provider"] = "FileSystem";
        process.StartInfo.Environment["Storage__RootPath"] = blobRoot;
        process.StartInfo.Environment["Logging__LogLevel__Default"] = "Warning";
        process.OutputDataReceived += (_, eventArgs) =>
        {
            if (!string.IsNullOrWhiteSpace(eventArgs.Data))
                serverLog.Enqueue(eventArgs.Data);
        };
        process.ErrorDataReceived += (_, eventArgs) =>
        {
            if (!string.IsNullOrWhiteSpace(eventArgs.Data))
                serverLog.Enqueue(eventArgs.Data);
        };
        process.Start();
        process.BeginOutputReadLine();
        process.BeginErrorReadLine();
        return process;
    }

    private async Task WaitForHealthAsync(TimeSpan? timeout = null)
    {
        using var client = new HttpClient { Timeout = TimeSpan.FromSeconds(2) };
        var budget = timeout ?? TimeSpan.FromSeconds(30);
        using var startupDeadline = new CancellationTokenSource(budget);
        while (!startupDeadline.IsCancellationRequested)
        {
            if (_process.HasExited)
            {
                try
                {
                    await _process.WaitForExitAsync(startupDeadline.Token);
                }
                catch (OperationCanceledException) when (startupDeadline.IsCancellationRequested)
                {
                    // Partial captured output is preferable to an unbounded
                    // wait for a pipe held open by an already detached child.
                }
                throw new InvalidOperationException("La PWA publicada se cerró antes de arrancar. " + ServerDiagnostics);
            }

            try
            {
                using var response = await client.GetAsync(Url + "/health", startupDeadline.Token);
                if (response.IsSuccessStatusCode)
                    return;
            }
            catch (HttpRequestException)
            {
                // The Kestrel listener has not opened yet.
            }
            catch (TaskCanceledException)
            {
                // A slow health request is still within the overall startup budget.
            }

            try
            {
                await Task.Delay(150, startupDeadline.Token);
            }
            catch (OperationCanceledException) when (startupDeadline.IsCancellationRequested)
            {
                break;
            }
        }

        throw new TimeoutException($"La PWA publicada no respondió a /health en {budget.TotalSeconds:g} segundos. " + ServerDiagnostics);
    }

    private static int ReservePort()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        return ((IPEndPoint)listener.LocalEndpoint).Port;
    }

    private static async Task DeleteTemporaryRootAsync(string root)
    {
        SqliteConnection.ClearAllPools();
        for (var attempt = 0; attempt < 8; attempt++)
        {
            try
            {
                if (Directory.Exists(root))
                    Directory.Delete(root, recursive: true);
                return;
            }
            catch (Exception error) when ((error is IOException or UnauthorizedAccessException) && attempt < 7)
            {
                SqliteConnection.ClearAllPools();
                await Task.Delay(TimeSpan.FromMilliseconds(125 * (attempt + 1)));
            }
        }
    }

    private static string HashToken(string token) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(token))).ToLowerInvariant();

    private static string FindRepositoryRoot()
    {
        for (var directory = new DirectoryInfo(AppContext.BaseDirectory); directory is not null; directory = directory.Parent)
        {
            if (File.Exists(Path.Combine(directory.FullName, "Wardrobe.sln")))
                return directory.FullName;
        }

        throw new DirectoryNotFoundException("No se encontró la raíz del repositorio del ropero.");
    }
}
