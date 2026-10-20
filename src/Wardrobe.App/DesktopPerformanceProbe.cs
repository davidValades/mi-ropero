using System.Collections.ObjectModel;
using System.Diagnostics;

namespace Wardrobe.App;

public sealed record DesktopPerformanceSnapshot(
    TimeSpan ShellReady,
    IReadOnlyDictionary<string, TimeSpan> SectionReady,
    int ThumbnailLoads,
    long ManagedAllocatedBytes);

/// <summary>
/// Keeps one local session's desktop responsiveness measurements in memory.
/// It deliberately has no I/O, telemetry or persistence behavior.
/// </summary>
public sealed class DesktopPerformanceProbe
{
    private readonly object _gate = new();
    private readonly Stopwatch _session = Stopwatch.StartNew();
    private readonly Dictionary<string, Stopwatch> _sectionsInProgress = new(StringComparer.Ordinal);
    private readonly Dictionary<string, TimeSpan> _sectionReady = new(StringComparer.Ordinal);
    private TimeSpan? _shellReady;
    private int _thumbnailLoads;

    public void MarkShellReady()
    {
        lock (_gate) _shellReady ??= _session.Elapsed;
    }

    public void BeginSection(string section)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(section);
        lock (_gate) _sectionsInProgress[section] = Stopwatch.StartNew();
    }

    public void EndSection(string section)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(section);
        lock (_gate)
        {
            if (!_sectionsInProgress.Remove(section, out var timer)) return;
            timer.Stop();
            _sectionReady[section] = timer.Elapsed;
        }
    }

    public void RecordThumbnailLoad()
    {
        lock (_gate) _thumbnailLoads++;
    }

    public DesktopPerformanceSnapshot Snapshot()
    {
        lock (_gate)
        {
            return new DesktopPerformanceSnapshot(
                _shellReady ?? _session.Elapsed,
                new ReadOnlyDictionary<string, TimeSpan>(new Dictionary<string, TimeSpan>(_sectionReady, StringComparer.Ordinal)),
                _thumbnailLoads,
                GC.GetTotalAllocatedBytes(precise: false));
        }
    }
}
