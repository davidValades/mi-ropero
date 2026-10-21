param(
    [Parameter(Mandatory=$true)][string]$Executable,
    [Parameter(Mandatory=$true)][string]$SourceData,
    [Parameter(Mandatory=$true)][string]$OutputFile,
    [int]$Repetitions = 3
)
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName UIAutomationClient
Add-Type -AssemblyName UIAutomationTypes
$sessionRoot = Join-Path ([System.IO.Path]::GetTempPath()) ('wardrobe-startup-review-' + [Guid]::NewGuid().ToString('N'))
$sessionData = Join-Path $sessionRoot 'data\wardrobe'
[System.IO.Directory]::CreateDirectory($sessionData) | Out-Null
Copy-Item -LiteralPath (Join-Path $SourceData 'wardrobe.db') -Destination (Join-Path $sessionData 'wardrobe.db')
Copy-Item -LiteralPath (Join-Path $SourceData 'photos') -Destination (Join-Path $sessionData 'photos') -Recurse
foreach ($name in @('ui-preferences.json','today-weather.json','primary-photo-preferences.json')) {
    $sourceFile = Join-Path $SourceData $name
    if (Test-Path -LiteralPath $sourceFile) { Copy-Item -LiteralPath $sourceFile -Destination (Join-Path $sessionData $name) }
}
$samples = @()
for ($iteration=1; $iteration -le $Repetitions; $iteration++) {
    $start = New-Object System.Diagnostics.ProcessStartInfo
    $start.FileName = $Executable
    $start.WorkingDirectory = $sessionRoot
    $start.UseShellExecute = $false
    $start.Environment['WARDROBE_API_BASE_URL'] = 'http://invalid.example/'
    $timer = [System.Diagnostics.Stopwatch]::StartNew()
    $process = [System.Diagnostics.Process]::Start($start)
    try {
        $window = [IntPtr]::Zero
        while ($timer.Elapsed.TotalSeconds -lt 45) {
            $process.Refresh()
            if ($process.HasExited) { throw "La versión terminó durante el arranque: $($process.ExitCode)" }
            $window = $process.MainWindowHandle
            if ($window -ne [IntPtr]::Zero) { break }
            [System.Threading.Thread]::Sleep(40)
        }
        if ($window -eq [IntPtr]::Zero) { throw 'No apareció la ventana en 45 segundos.' }
        $windowMs = [Math]::Round($timer.Elapsed.TotalMilliseconds)
        $idle = $process.WaitForInputIdle(30000)
        $idleMs = [Math]::Round($timer.Elapsed.TotalMilliseconds)
        $automationRoot = [System.Windows.Automation.AutomationElement]::FromHandle($window)
        $navigation = @()
        foreach ($automationId in @('SideNavArmarioButton','DashboardButton')) {
            $condition = New-Object System.Windows.Automation.PropertyCondition([System.Windows.Automation.AutomationElement]::AutomationIdProperty, $automationId)
            $button = $automationRoot.FindFirst([System.Windows.Automation.TreeScope]::Descendants, $condition)
            if ($null -eq $button) { $navigation += [pscustomobject]@{ id=$automationId; supported=$false }; continue }
            $navigationTimer = [System.Diagnostics.Stopwatch]::StartNew()
            $pattern = $button.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern)
            $pattern.Invoke()
            [System.Threading.Thread]::Sleep(100)
            $navIdle = $process.WaitForInputIdle(15000)
            $navigation += [pscustomobject]@{ id=$automationId; supported=$true; inputIdleMs=[Math]::Round($navigationTimer.Elapsed.TotalMilliseconds); idle=$navIdle }
        }
        [System.Threading.Thread]::Sleep(1500)
        $process.Refresh()
        $samples += [pscustomobject]@{ iteration=$iteration; windowMs=$windowMs; firstInputIdleMs=$idleMs; idle=$idle; workingSetMiB=[Math]::Round($process.WorkingSet64/1MB,1); privateMiB=[Math]::Round($process.PrivateMemorySize64/1MB,1); navigation=$navigation }
    }
    finally {
        if (!$process.HasExited) { $process.CloseMainWindow() | Out-Null; if (!$process.WaitForExit(5000)) { $process.Kill($true); $process.WaitForExit() } }
        $process.Dispose()
    }
}
$result = [pscustomobject]@{ executable=$Executable; measuredAt=[DateTimeOffset]::Now.ToString('O'); conditions='Warm filesystem cache; copied real catalogue/photos; API configuration disabled; UI Automation input-idle is not first photo or completed recommendations'; sessionRoot=$sessionRoot; samples=$samples }
$result | ConvertTo-Json -Depth 8 | Set-Content -LiteralPath $OutputFile -Encoding utf8
$result | ConvertTo-Json -Depth 8
