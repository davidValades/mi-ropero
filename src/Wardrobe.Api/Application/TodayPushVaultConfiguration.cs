using System.Data;
using System.Data.Common;
using Microsoft.EntityFrameworkCore;
using Wardrobe.Api.Storage;

namespace Wardrobe.Api.Application;

public static class TodayPushVaultConfiguration
{
    private static readonly IReadOnlyDictionary<string, string> Keys = new Dictionary<string, string>
    {
        ["wardrobe_today_public_key"] = "TodayPush:PublicKey",
        ["wardrobe_today_private_key"] = "TodayPush:PrivateKey",
        ["wardrobe_today_subject"] = "TodayPush:Subject",
        ["wardrobe_today_dispatch_secret"] = "TodayPush:DispatchSecret"
    };

    public static async Task LoadAsync(IServiceProvider services, IConfiguration configuration, CancellationToken ct = default)
    {
        // Explicit server configuration always takes precedence over the optional Vault source.
        if (Keys.Values.Any(key => !string.IsNullOrWhiteSpace(configuration[key]))) return;
        await using var scope = services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<WardrobeDbContext>();
        if (!db.Database.IsNpgsql()) return;
        var connection = db.Database.GetDbConnection();
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(12));
        try
        {
            await connection.OpenAsync(timeout.Token);
            await using var command = connection.CreateCommand();
            command.CommandText = """
                SELECT name, decrypted_secret FROM vault.decrypted_secrets
                WHERE name IN ('wardrobe_today_public_key', 'wardrobe_today_private_key',
                               'wardrobe_today_subject', 'wardrobe_today_dispatch_secret')
                """;
            command.CommandTimeout = 10;
            var values = new Dictionary<string, string?>();
            await using (var reader = await command.ExecuteReaderAsync(timeout.Token))
            {
                while (await reader.ReadAsync(timeout.Token))
                    values.Add(Keys[reader.GetString(0)], reader.GetString(1));
            }
            var candidate = new ConfigurationBuilder().AddInMemoryCollection(values).Build();
            if (!new TodayPushSettings(candidate).IsConfigured) return;
            foreach (var (key, value) in values) configuration[key] = value;
        }
        catch (Exception error) when (error is DbException or OperationCanceledException or TimeoutException)
        {
            services.GetRequiredService<ILoggerFactory>().CreateLogger(nameof(TodayPushVaultConfiguration))
                .LogWarning("No se pudo cargar la configuración opcional de avisos desde Vault ({FailureType}).", error.GetType().Name);
        }
        finally
        {
            if (connection.State != ConnectionState.Closed) await connection.CloseAsync();
        }
    }
}
