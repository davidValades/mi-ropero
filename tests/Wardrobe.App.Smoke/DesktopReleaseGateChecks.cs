using System.Diagnostics;
using System.IO;
using System.Reflection;

internal static partial class Program
{
    private static void RunDesktopReleaseGate(string workspace)
    {
        RunReleaseCheck("process capture", "--release-process-check");
        RunReleaseCheck("startup", "--startup-check");
        RunReleaseCheck("startup window", "--startup-window-check");
        RunReleaseCheck("gallery layout", "--gallery-layout-check");
        foreach (var scenario in new[] { "scrollbars", "gallery", "detail", "picker", "today" })
            RunReleaseCheck("visual polish " + scenario, "--visual-polish-check", scenario);
        RunReleaseCheck("thumbnail cache", "--thumbnail-check");
        RunReleaseCheck("async photo races", "--async-photo-check");
        RunReleaseCheck("atomic photo skeleton", "--photo-batch-check");
        RunReleaseCheck("deferred photo restoration", "--deferred-photo-check");
        foreach (var scenario in new[] { "information", "skeleton-batch", "navigation", "editor", "freshness", "photo-click", "primary-viewer", "overlay", "editor-freshness", "reload",
            "editor-cancel-pending", "editor-secondary", "editor-before-apply" })
            RunReleaseCheck("garment detail " + scenario, "--garment-detail-check", scenario);
        RunDesktopPerformanceBaseline();
        RunPhotoStartupChecks();

        RunReleaseCheck("motion", "--motion-check");
        RunReleaseCheck("sidebar", "--sidebar-layout-check");
        RunReleaseCheck("integrated sidebar shell", "--sidebar-shell-check", Path.Combine(AppContext.BaseDirectory, "artifacts", "sidebar"));
        RunReleaseCheck("shell", workspace, "--chrome-check");
        RunReleaseCheck("today", workspace, "--today-check");
        RunReleaseCheck("today entry ownership", "--today-entry-owner-check");
        RunReleaseCheck("today local-first", "--today-local-first-check");
        RunReleaseCheck("today unsaved wear", "--today-wear-check");
        RunReleaseCheck("navigation", workspace, "--today-navigation-check");
        RunReleaseCheck("settings favorites", "--integration-review-check", "favorites");
        RunReleaseCheck("settings history garment", "--integration-review-check", "calendar");
        RunReleaseCheck("statistics disclosure labels", "--integration-review-check", "statistics");
        RunReleaseCheck("statistics view reuse", "--integration-review-check", "statistics-reuse");
        RunReleaseCheck("statistics freshness", "--integration-review-check", "statistics-freshness");
        RunReleaseCheck("wear calendar and statistics", Path.Combine(AppContext.BaseDirectory, "artifacts", "wear-insights"), "--wear-insights-check");
        RunReleaseCheck("gallery navigation", workspace, "--navigation-check");
        RunReleaseCheck("native gallery", workspace, "--gallery-review-check");
        RunReleaseCheck("details and outfits", workspace, "--details-builder-check");
        RunReleaseCheck("responsive composer", Path.Combine(AppContext.BaseDirectory, "artifacts", "composer"), "--composer-layout-check");
        RunReleaseCheck("contextual garment editor", workspace, "--editor-check");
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

        using var process = new Process { StartInfo = start };
        var result = ReleaseProcessRunner.RunAsync(process, TimeSpan.FromMinutes(2), CancellationToken.None).GetAwaiter().GetResult();
        if (result.ExitCode != 0)
            throw new InvalidOperationException("La comprobación de " + name + " falló." + Environment.NewLine + result.Output + result.Error);

        Console.WriteLine("PASS: Release gate " + name + ".");
    }
}
