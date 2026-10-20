using System.Diagnostics;
using System.IO;
using System.Reflection;

internal static partial class Program
{
    private static void RunDesktopReleaseGate(string workspace)
    {
        RunDesktopPerformanceBaseline();
        RunPhotoStartupChecks();

        RunReleaseCheck("motion", "--motion-check");
        RunReleaseCheck("sidebar", "--sidebar-layout-check");
        RunReleaseCheck("shell", workspace, "--chrome-check");
        RunReleaseCheck("today", workspace, "--today-check");
        RunReleaseCheck("navigation", workspace, "--today-navigation-check");
        RunReleaseCheck("details and outfits", workspace, "--details-builder-check");
        RunReleaseCheck("sync", workspace, "--sync-check");

        Console.WriteLine("PASS: Desktop release gate completed offline-safe visual, photo, navigation and sync checks.");
    }

    private static void RunReleaseCheck(string name, params string[] arguments)
    {
        var entryAssembly = Assembly.GetEntryAssembly()?.Location
            ?? throw new InvalidOperationException("No se pudo localizar el ejecutable de pruebas.");
        var executable = Environment.ProcessPath ?? "dotnet";
        var start = new ProcessStartInfo(executable) { UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true };
        if (Path.GetFileNameWithoutExtension(executable).Equals("dotnet", StringComparison.OrdinalIgnoreCase))
            start.ArgumentList.Add(entryAssembly);
        foreach (var argument in arguments) start.ArgumentList.Add(argument);

        using var process = Process.Start(start) ?? throw new InvalidOperationException("No se pudo iniciar la comprobación de " + name + ".");
        var output = process.StandardOutput.ReadToEnd();
        var errors = process.StandardError.ReadToEnd();
        if (!process.WaitForExit((int)TimeSpan.FromMinutes(2).TotalMilliseconds))
        {
            process.Kill(entireProcessTree: true);
            process.WaitForExit();
            throw new TimeoutException("La comprobación de " + name + " superó dos minutos y se detuvo.");
        }
        if (process.ExitCode != 0)
            throw new InvalidOperationException("La comprobación de " + name + " falló." + Environment.NewLine + output + errors);

        Console.WriteLine("PASS: Release gate " + name + ".");
    }
}
