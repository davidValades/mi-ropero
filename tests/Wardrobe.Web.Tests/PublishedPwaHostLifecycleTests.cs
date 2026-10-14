using System.Collections.Concurrent;
using System.Diagnostics;
using System.Reflection;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Xunit;

namespace Wardrobe.Web.Tests;

[Collection("Published PWA lifecycle")]
public sealed class PublishedPwaHostLifecycleTests
{
    [Fact]
    public async Task HealthRequestTimeoutIsRetriedUntilTheServerIsReady()
    {
        var builder = WebApplication.CreateBuilder();
        builder.Logging.ClearProviders();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        await using var server = builder.Build();
        var requests = 0;
        server.MapGet("/health", async (HttpContext context) =>
        {
            if (Interlocked.Increment(ref requests) == 1)
            {
                // Deliberately exceed the host's two-second request timeout,
                // without exceeding its overall thirty-second startup budget.
                await Task.Delay(TimeSpan.FromMilliseconds(2600));
            }
            context.Response.StatusCode = StatusCodes.Status200OK;
        });
        await server.StartAsync();
        var url = server.Services.GetRequiredService<IServer>()
            .Features.Get<IServerAddressesFeature>()!.Addresses.Single();
        using var process = Process.GetCurrentProcess();
        var host = CreateHost(process, new ConcurrentQueue<string>(), url);

        await WaitForHealthAsync(host);

        Assert.True(requests >= 2, "A slow health request must not abort startup before the server becomes ready.");
    }

    [Fact]
    public async Task ExitedServerReportsTheCapturedDiagnosticWithoutReadingRedirectedStreamsTwice()
    {
        var logs = new ConcurrentQueue<string>();
        using var process = new Process
        {
            StartInfo = new ProcessStartInfo("dotnet")
            {
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true
            }
        };
        process.StartInfo.ArgumentList.Add("__wardrobe_invalid_command__");
        process.OutputDataReceived += (_, data) => { if (data.Data is not null) logs.Enqueue(data.Data); };
        process.ErrorDataReceived += (_, data) => { if (data.Data is not null) logs.Enqueue(data.Data); };
        process.Start();
        process.BeginOutputReadLine();
        process.BeginErrorReadLine();
        await process.WaitForExitAsync();
        Assert.NotEqual(0, process.ExitCode);
        Assert.NotEmpty(logs);
        var host = CreateHost(process, logs, "http://127.0.0.1:1");

        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => WaitForHealthAsync(host));

        Assert.Contains("La PWA publicada se cerró antes de arrancar.", error.Message);
        Assert.Contains(string.Join(Environment.NewLine, logs), error.Message);
    }

    [Fact]
    public async Task FailedStartupStopsItsPublishedChildBeforeRemovingTheTemporaryFiles()
    {
        PublishedPwaHost? captured = null;
        var startupError = new InvalidOperationException("Controlled startup failure");
        var processId = 0;
        var root = "";
        try
        {
            var error = await Record.ExceptionAsync(() => PublishedPwaHost.StartAsync(checkHealth: async host =>
            {
                captured = host;
                processId = GetProcess(host).Id;
                root = GetRoot(host);
                await WaitForHealthAsync(host);
                throw startupError;
            }));

            Assert.NotNull(captured);
            Assert.Same(startupError, error);
            Assert.False(IsProcessRunning(processId), "The failed startup must not leave a published API child running.");
            Assert.False(Directory.Exists(root), "The child must release its DLLs before the owned temporary directory is deleted.");
        }
        finally
        {
            if (captured is not null) await CleanupCapturedHostAsync(captured);
        }
    }

    [Fact]
    public async Task CleanupFailureIsRetainedWithoutReplacingTheOriginalStartupError()
    {
        PublishedPwaHost? captured = null;
        var startupError = new InvalidOperationException("Original startup failure");
        var cleanupError = new IOException("Controlled temporary cleanup failure");
        var processId = 0;
        try
        {
            var error = await Record.ExceptionAsync(() => PublishedPwaHost.StartAsync(checkHealth: async host =>
            {
                captured = host;
                processId = GetProcess(host).Id;
                await WaitForHealthAsync(host);
                throw startupError;
            }, deleteTemporaryRoot: _ => Task.FromException(cleanupError)));

            Assert.NotNull(captured);
            Assert.Same(startupError, error);
            Assert.Same(cleanupError, error.Data["TemporaryRootCleanupError"]);
            Assert.False(IsProcessRunning(processId));
        }
        finally
        {
            if (captured is not null) await CleanupCapturedHostAsync(captured);
        }
    }

    [Fact]
    public async Task ExitedServerWithInheritedOutputCannotOverrunTheReadinessBudget()
    {
        var (parent, child, logs) = await StartOutputHolderAsync();
        using (parent)
        using (child)
        {
            var host = CreateHost(parent, logs, "http://127.0.0.1:1");
            var waiting = WaitForHealthAsync(host, TimeSpan.FromMilliseconds(150));
            try
            {
                var error = await Assert.ThrowsAsync<InvalidOperationException>(() => waiting.WaitAsync(TimeSpan.FromSeconds(2)));
                Assert.Contains("La PWA publicada se cerró antes de arrancar.", error.Message);
            }
            finally
            {
                child.Kill(entireProcessTree: true);
                await child.WaitForExitAsync();
                try { await waiting; } catch (InvalidOperationException) { }
            }
        }
    }

    [Fact]
    public async Task OutputDrainingCannotBlockProcessCleanupIndefinitely()
    {
        var (parent, child, logs) = await StartOutputHolderAsync();
        using (parent)
        using (child)
        {
            var host = CreateHost(parent, logs, "http://127.0.0.1:1");
            var stopping = (Task)typeof(PublishedPwaHost).GetMethod("StopProcessAsync", BindingFlags.Instance | BindingFlags.NonPublic)!
                .Invoke(host, [TimeSpan.FromMilliseconds(150)])!;
            try
            {
                var error = await Assert.ThrowsAsync<TimeoutException>(() => stopping.WaitAsync(TimeSpan.FromSeconds(2)));
                Assert.Contains("proceso de prueba", error.Message);
            }
            finally
            {
                child.Kill(entireProcessTree: true);
                await child.WaitForExitAsync();
                try { await stopping; } catch (TimeoutException) { }
            }
        }
    }

    [Fact]
    public async Task InFlightHealthRequestCannotOverrunTheReadinessBudget()
    {
        var builder = WebApplication.CreateBuilder();
        builder.Logging.ClearProviders();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        await using var server = builder.Build();
        server.MapGet("/health", async (HttpContext context) =>
        {
            await Task.Delay(TimeSpan.FromSeconds(10), context.RequestAborted);
            context.Response.StatusCode = StatusCodes.Status200OK;
        });
        await server.StartAsync();
        var url = server.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.Single();
        using var process = Process.GetCurrentProcess();
        var host = CreateHost(process, new ConcurrentQueue<string>(), url);
        var waiting = WaitForHealthAsync(host, TimeSpan.FromMilliseconds(150));
        try
        {
            var error = await Assert.ThrowsAsync<TimeoutException>(() => waiting.WaitAsync(TimeSpan.FromSeconds(1)));
            Assert.Contains("/health", error.Message);
        }
        finally
        {
            try { await waiting; } catch (TimeoutException) { }
        }
    }

    private static async Task<(Process Parent, Process Child, ConcurrentQueue<string> Logs)> StartOutputHolderAsync()
    {
        var repository = (string)typeof(PublishedPwaHost).GetMethod("FindRepositoryRoot", BindingFlags.Static | BindingFlags.NonPublic)!.Invoke(null, null)!;
        var logs = new ConcurrentQueue<string>();
        var childId = new TaskCompletionSource<int>(TaskCreationOptions.RunContinuationsAsynchronously);
        var parent = new Process { StartInfo = new ProcessStartInfo("node")
        {
            UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true
        }};
        parent.StartInfo.ArgumentList.Add(Path.Combine(repository, "tests", "Wardrobe.Web.Tests", "fixtures", "process-output-holder.mjs"));
        parent.OutputDataReceived += (_, data) =>
        {
            if (data.Data is null) return;
            logs.Enqueue(data.Data);
            if (data.Data.StartsWith("CHILD:") && int.TryParse(data.Data[6..], out var id)) childId.TrySetResult(id);
        };
        parent.ErrorDataReceived += (_, data) => { if (data.Data is not null) logs.Enqueue(data.Data); };
        parent.Start();
        parent.BeginOutputReadLine();
        parent.BeginErrorReadLine();
        var child = Process.GetProcessById(await childId.Task.WaitAsync(TimeSpan.FromSeconds(10)));
        var deadline = Stopwatch.StartNew();
        while (!parent.HasExited && deadline.Elapsed < TimeSpan.FromSeconds(5)) await Task.Delay(10);
        Assert.True(parent.HasExited, "Only the descendant should remain alive holding the redirected output.");
        return (parent, child, logs);
    }

    private static PublishedPwaHost CreateHost(Process process, ConcurrentQueue<string> logs, string url)
    {
        var constructor = typeof(PublishedPwaHost).GetConstructors(BindingFlags.Instance | BindingFlags.NonPublic).Single();
        return (PublishedPwaHost)constructor.Invoke([
            Path.Combine(Path.GetTempPath(), "wardrobe-pwa-test-" + Guid.NewGuid().ToString("N")),
            process, logs, url, "synthetic-session", Guid.NewGuid()
        ]);
    }

    private static Task WaitForHealthAsync(PublishedPwaHost host, TimeSpan? timeout = null) =>
        (Task)typeof(PublishedPwaHost).GetMethod("WaitForHealthAsync", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(host, [timeout])!;

    private static Process GetProcess(PublishedPwaHost host) =>
        (Process)typeof(PublishedPwaHost).GetField("_process", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(host)!;

    private static string GetRoot(PublishedPwaHost host) =>
        (string)typeof(PublishedPwaHost).GetField("_temporaryRoot", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(host)!;

    private static bool IsProcessRunning(int id)
    {
        try
        {
            using var process = Process.GetProcessById(id);
            return !process.HasExited;
        }
        catch (ArgumentException)
        {
            return false;
        }
    }

    private static async Task CleanupCapturedHostAsync(PublishedPwaHost host)
    {
        // The test owns this exact host, process and GUID-scoped directory.
        // This fallback also releases resources after the deliberately RED run.
        var process = GetProcess(host);
        try
        {
            if (!process.HasExited) process.Kill(entireProcessTree: true);
            await process.WaitForExitAsync();
        }
        catch (InvalidOperationException)
        {
            // The corrected host has already disposed its process handle.
        }
        finally
        {
            process.Dispose();
        }
        var root = Path.GetFullPath(GetRoot(host));
        Assert.Equal(Path.GetFullPath(Path.GetTempPath()).TrimEnd(Path.DirectorySeparatorChar),
            Path.GetDirectoryName(root));
        Assert.StartsWith("wardrobe-pwa-test-", Path.GetFileName(root));
        await (Task)typeof(PublishedPwaHost).GetMethod("DeleteTemporaryRootAsync", BindingFlags.Static | BindingFlags.NonPublic)!.Invoke(null, [root])!;
        Assert.False(Directory.Exists(root));
    }
}

// These regressions also publish the API. Do not write the shared publish
// intermediates concurrently with the existing published-browser fixtures.
[CollectionDefinition("Published PWA lifecycle", DisableParallelization = true)]
public sealed class PublishedPwaHostLifecycleCollection;
