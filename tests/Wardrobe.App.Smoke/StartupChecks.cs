using Wardrobe.App;

internal static partial class Program
{
    private static async Task RunStartupChecks()
    {
        var attempts = 0;
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var startup = new DesktopStartupCoordinator(async ct =>
        {
            if (Interlocked.Increment(ref attempts) == 1) throw new System.IO.IOException("Disk temporarily unavailable");
            await release.Task.WaitAsync(ct);
        });
        try { await startup.InitializeAsync(); throw new InvalidOperationException("Missing startup error"); }
        catch (System.IO.IOException) { Require(startup.State == DesktopStartupState.Failed, "Startup reports a recoverable initialization failure"); }
        var retried = startup.InitializeAsync();
        Require(startup.State == DesktopStartupState.Starting && !retried.IsCompleted && ReferenceEquals(retried, startup.InitializeAsync()),
            "Initialization yields for first drawing and concurrent requests share one load");
        release.SetResult(); await retried;
        Require(startup.State == DesktopStartupState.Ready && attempts == 2, "Retry reaches Ready without repeating successful initialization");
        await startup.InitializeAsync(); Require(attempts == 2, "Ready session is reused");
        using var cancelled = new DesktopStartupCoordinator(ct => Task.Delay(Timeout.Infinite, ct));
        var pending = cancelled.InitializeAsync(); cancelled.Dispose();
        try { await pending; throw new InvalidOperationException("Closed startup completed"); }
        catch (OperationCanceledException) { Require(cancelled.State == DesktopStartupState.Stopped, "Closing cancels startup and never publishes Ready afterwards"); }
        Console.WriteLine("PASS: Desktop startup coordination checks.");
    }
}
