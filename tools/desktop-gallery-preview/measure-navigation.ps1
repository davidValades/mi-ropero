param(
    [Parameter(Mandatory=$true)][string]$Executable,
    [Parameter(Mandatory=$true)][string]$SessionRoot,
    [Parameter(Mandatory=$true)][string]$OutputFile,
    [int]$Cycles = 20
)
$ErrorActionPreference = 'Stop'
$resolvedSession = [System.IO.Path]::GetFullPath($SessionRoot)
$temporaryPrefix = Join-Path ([System.IO.Path]::GetTempPath()) 'wardrobe-startup-review-'
if (!$resolvedSession.StartsWith($temporaryPrefix, [StringComparison]::OrdinalIgnoreCase) -or !(Test-Path -LiteralPath (Join-Path $resolvedSession 'data\wardrobe\wardrobe.db'))) {
    throw 'Use only a disposable catalogue copy created by measure-startup.ps1.'
}
Add-Type -AssemblyName UIAutomationClient
Add-Type -AssemblyName UIAutomationTypes
$start = New-Object System.Diagnostics.ProcessStartInfo
$start.FileName = $Executable
$start.WorkingDirectory = $resolvedSession
$start.UseShellExecute = $false
$start.Environment['WARDROBE_API_BASE_URL'] = 'http://invalid.example/'
$process = [System.Diagnostics.Process]::Start($start)
try {
    $startup = [System.Diagnostics.Stopwatch]::StartNew()
    while ($process.MainWindowHandle -eq [IntPtr]::Zero -and $startup.Elapsed.TotalSeconds -lt 30) { [Threading.Thread]::Sleep(40); $process.Refresh() }
    if ($process.MainWindowHandle -eq [IntPtr]::Zero) { throw 'No native window appeared.' }
    $root = [System.Windows.Automation.AutomationElement]::FromHandle($process.MainWindowHandle)
    function Find-Element([string]$Id) {
        $condition = New-Object System.Windows.Automation.PropertyCondition([System.Windows.Automation.AutomationElement]::AutomationIdProperty, $Id)
        $element = $root.FindFirst([System.Windows.Automation.TreeScope]::Descendants, $condition)
        if ($null -eq $element) { throw "Missing navigation element: $Id" }
        return $element
    }
    function Invoke-Element($Element) {
        $timer = [Diagnostics.Stopwatch]::StartNew()
        $Element.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke()
        $idle = $process.WaitForInputIdle(10000)
        if (!$idle) { throw 'Native dispatcher stopped responding.' }
        return [Math]::Round($timer.Elapsed.TotalMilliseconds, 1)
    }
    $armario = Find-Element 'SideNavArmarioButton'
    $today = Find-Element 'TodayButton'
    $outfits = Find-Element 'DashboardButton'
    while (!$outfits.Current.IsEnabled -and $startup.Elapsed.TotalSeconds -lt 30) { [Threading.Thread]::Sleep(40) }
    if (!$outfits.Current.IsEnabled) { throw 'Catalogue initialization did not enable navigation.' }
    try {
        $transform = $root.GetCurrentPattern([System.Windows.Automation.TransformPattern]::Pattern)
        if ($transform.Current.CanResize) { $transform.Resize(1280, 800) }
    } catch [System.InvalidOperationException] { }
    $samples = @()
    for ($cycle = 1; $cycle -le $Cycles; $cycle++) {
        $wardrobeMs = Invoke-Element $armario
        [Threading.Thread]::Sleep(150)
        $outfitsMs = Invoke-Element $outfits
        [Threading.Thread]::Sleep(150)
        $closeMs = Invoke-Element (Find-Element 'CloseButton')
        $todayMs = Invoke-Element $today
        [Threading.Thread]::Sleep(250)
        $process.Refresh()
        $samples += [pscustomobject]@{ cycle=$cycle; wardrobeInvokeMs=$wardrobeMs; outfitsInvokeMs=$outfitsMs; todayInvokeMs=$todayMs; closeInvokeMs=$closeMs; workingSetMiB=[Math]::Round($process.WorkingSet64/1MB,1); privateMiB=[Math]::Round($process.PrivateMemorySize64/1MB,1) }
    }
    [Threading.Thread]::Sleep(3000)
    $process.Refresh()
    $result = [pscustomobject]@{ executable=$Executable; sessionRoot=$resolvedSession; measuredAt=[DateTimeOffset]::Now.ToString('O'); conditions='Disposable real catalogue copy, API disabled, repeated Today/Armario/saved-outfits; UIA invoke/input-idle latency is not an exact visual render metric'; windowBounds=$root.Current.BoundingRectangle.ToString(); samples=$samples; settledWorkingSetMiB=[Math]::Round($process.WorkingSet64/1MB,1); settledPrivateMiB=[Math]::Round($process.PrivateMemorySize64/1MB,1) }
    $result | ConvertTo-Json -Depth 8 | Set-Content -LiteralPath $OutputFile -Encoding utf8
    [pscustomobject]@{ Cycles=$samples.Count; SettledWorkingSetMiB=$result.settledWorkingSetMiB; PeakWorkingSetMiB=($samples.workingSetMiB | Measure-Object -Maximum).Maximum; WindowBounds=$result.windowBounds }
}
finally {
    if (!$process.HasExited) { $process.CloseMainWindow() | Out-Null; if (!$process.WaitForExit(5000)) { $process.Kill($true); $process.WaitForExit() } }
    $process.Dispose()
}
