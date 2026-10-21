using System.Diagnostics;
using System.IO;
using System.Reflection;

internal static partial class Program
{
    private static Process CreateReleaseFixture(params string[] arguments)
    {
        var executable = Environment.ProcessPath ?? "dotnet";
        var start = new ProcessStartInfo(executable) { UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true, CreateNoWindow = true };
        if (Path.GetFileNameWithoutExtension(executable).Equals("dotnet", StringComparison.OrdinalIgnoreCase))
            start.ArgumentList.Add(Assembly.GetEntryAssembly()!.Location);
        start.ArgumentList.Add("--release-process-fixture");
        foreach (var argument in arguments) start.ArgumentList.Add(argument);
        return new Process { StartInfo = start };
    }

    private static void ReleaseProcessFixture(string[] args)
    {
        switch (args[1])
        {
            case "success": Console.Write("finished"); Console.Error.Write("diagnostic"); return;
            case "nonzero": Console.Error.Write("fixture rejected"); Environment.ExitCode = 17; return;
            case "burst": Console.Error.Write(new string('E', 512 * 1024)); Console.Out.Write(new string('O', 512 * 1024)); return;
            case "tree":
                using (var child = CreateReleaseFixture("wait"))
                {
                    child.Start();
                    File.WriteAllText(args[2], child.Id.ToString());
                    Thread.Sleep(Timeout.Infinite);
                }
                return;
            case "orphan":
                using (var child = CreateReleaseFixture("wait"))
                {
                    child.StartInfo.RedirectStandardOutput = child.StartInfo.RedirectStandardError = false;
                    child.Start(); File.WriteAllText(args[2], child.Id.ToString());
                    Console.Write("parent-ended");
                }
                return;
            case "wait": Thread.Sleep(Timeout.Infinite); return;
            default: throw new ArgumentException("Fixture no reconocida.");
        }
    }

    private static async Task RunReleaseProcessChecksAsync()
    {
        using (var process = CreateReleaseFixture("success"))
        {
            var result = await ReleaseProcessRunner.RunAsync(process, TimeSpan.FromSeconds(10), default);
            Require(result.ExitCode == 0 && result.Output == "finished" && result.Error == "diagnostic",
                "Release runner preserves successful output and diagnostics");
        }
        using (var process = CreateReleaseFixture("burst"))
        {
            var result = await ReleaseProcessRunner.RunAsync(process, TimeSpan.FromSeconds(10), default);
            Require(result.ExitCode == 0 && result.Output == new string('O', 512 * 1024) && result.Error == new string('E', 512 * 1024),
                "Release runner drains both saturated pipes without deadlocking");
        }
        using (var process = CreateReleaseFixture("nonzero"))
        {
            var result = await ReleaseProcessRunner.RunAsync(process, TimeSpan.FromSeconds(10), default);
            Require(result.ExitCode == 17 && result.Error == "fixture rejected",
                "Release runner reports a failing exit code without swallowing diagnostics");
        }
        var pidFile = Path.Combine(Path.GetTempPath(), "wardrobe-release-child-" + Guid.NewGuid().ToString("N"));
        using (var process = CreateReleaseFixture("tree", pidFile))
        {
            try
            {
                await ReleaseProcessRunner.RunAsync(process, TimeSpan.FromSeconds(2), default);
                throw new InvalidOperationException("A hanging process was reported as successful.");
            }
            catch (TimeoutException)
            {
                Require(process.HasExited && File.Exists(pidFile), "Release timeout covers inherited open output pipes");
                var childId = int.Parse(File.ReadAllText(pidFile));
                var childStopped = false;
                try { using var child = Process.GetProcessById(childId); childStopped = child.HasExited || child.WaitForExit(2000); }
                catch (ArgumentException) { childStopped = true; }
                Require(childStopped, "Release timeout terminates the entire child process tree");
            }
            finally { File.Delete(pidFile); }
        }
        using (var process = CreateReleaseFixture("wait"))
        using (var cancellation = new CancellationTokenSource(TimeSpan.FromMilliseconds(300)))
        {
            try
            {
                await ReleaseProcessRunner.RunAsync(process, TimeSpan.FromSeconds(10), cancellation.Token);
                throw new InvalidOperationException("A cancelled run was reported as successful.");
            }
            catch (OperationCanceledException) when (cancellation.IsCancellationRequested)
            { Require(process.HasExited, "Release cancellation cleans up the running process"); }
        }
        using (var process = CreateReleaseFixture("orphan", pidFile))
        {
            try
            {
                try { await ReleaseProcessRunner.RunAsync(process, TimeSpan.FromSeconds(2), default); throw new InvalidOperationException("Orphan kept output alive but runner succeeded"); }
                catch (TimeoutException)
                {
                    Require(process.HasExited, "Orphan fixture parent has exited before timeout");
                    var stopped = false;
                    try { using var child = Process.GetProcessById(int.Parse(File.ReadAllText(pidFile))); stopped = child.HasExited || child.WaitForExit(2000); }
                    catch (ArgumentException) { stopped = true; }
                    Require(stopped, "Timeout cleans descendants even after their parent has already exited");
                }
            }
            finally
            {
                if (File.Exists(pidFile))
                {
                    try { using var child = Process.GetProcessById(int.Parse(File.ReadAllText(pidFile))); if (!child.HasExited && child.ProcessName == "Wardrobe.App.Smoke") { child.Kill(true); child.WaitForExit(2000); } }
                    catch (ArgumentException) { }
                    File.Delete(pidFile);
                }
            }
        }
        Console.WriteLine("PASS: Release process checks completed (8 assertions).");
    }
}
