param(
    [Parameter(Mandatory)] [string] $Executable,
    [Parameter(Mandatory)] [string] $Output,
    [ValidateRange(5, 86400)] [int] $Seconds = 600,
    [ValidateRange(1, 60)] [int] $Interval = 5,
    [string[]] $Features = @('dynamic-island'),
    [string] $Scenario = 'idle'
)

$ErrorActionPreference = 'Stop'
if (Get-Process Dako -ErrorAction SilentlyContinue) {
    throw 'Close the running Dako instance before starting the measurement.'
}

$exePath = (Resolve-Path -LiteralPath $Executable).Path
$outputPath = $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($Output)
New-Item -ItemType Directory -Force (Split-Path -Parent $outputPath) | Out-Null
if (Test-Path -LiteralPath $outputPath) {
    throw "Choose a new output path so the samples belong to one run. Existing file is $outputPath."
}
$profilePath = Join-Path ([IO.Path]::GetTempPath()) ("dako-measure-" + [guid]::NewGuid().ToString('N') + '.json')
$previousOverlay = $env:DAKO_SHARED_SETTINGS
$startedProcess = $null

if (-not ('DakoMeasurement.Native' -as [type])) {
    Add-Type -Namespace DakoMeasurement -Name Native -MemberDefinition @'
[System.Runtime.InteropServices.DllImport("user32.dll")]
public static extern uint GetGuiResources(System.IntPtr process, uint flags);
'@
}

try {
    @{ Version = 1; InstalledFeatures = $Features; IslandTopBar = $true
       WindowsKeySystemMenu = $true; IslandCalendarCountdown = $false; IslandCalendarTimeLeft = $false
       IslandCalendarCountdownChoices = @{}; IslandCalendarFile = $null; IslandShowCodexActivity = $false
       IslandShowClaudeActivity = $false; IslandShowCopilotActivity = $false; IslandShowOpenCodeActivity = $false
       IslandDownloadsFolder = $null } | ConvertTo-Json | Set-Content -LiteralPath $profilePath
    $env:DAKO_SHARED_SETTINGS = $profilePath
    $startedProcess = Start-Process -FilePath $exePath -PassThru -WindowStyle Hidden
    $clock = [Diagnostics.Stopwatch]::StartNew()
    $powerPlan = (powercfg /getactivescheme | Out-String).Trim()
    do {
        $startedProcess.Refresh()
        if ($startedProcess.HasExited) {
            throw "Dako exited during the measurement with code $($startedProcess.ExitCode)."
        }
        [pscustomobject] @{
            Scenario = $Scenario
            Timestamp = [DateTimeOffset]::Now.ToString('o')
            Seconds = [Math]::Round($clock.Elapsed.TotalSeconds, 3)
            CpuSeconds = $startedProcess.TotalProcessorTime.TotalSeconds
            PrivateBytes = $startedProcess.PrivateMemorySize64
            WorkingSetBytes = $startedProcess.WorkingSet64
            Handles = $startedProcess.HandleCount
            Threads = $startedProcess.Threads.Count
            GdiObjects = [DakoMeasurement.Native]::GetGuiResources($startedProcess.Handle, 0)
            LogicalProcessors = [Environment]::ProcessorCount
            PowerPlan = $powerPlan
        } | Export-Csv -LiteralPath $outputPath -NoTypeInformation -Append
        if ($clock.Elapsed.TotalSeconds -ge $Seconds) { break }
        Start-Sleep -Seconds $Interval
    } while ($true)
}
finally {
    if ($null -ne $startedProcess -and -not $startedProcess.HasExited) {
        $stopProcess = Start-Process -FilePath $exePath -ArgumentList '--shutdown' -PassThru -WindowStyle Hidden
        $stopProcess.WaitForExit(15000) | Out-Null
    }
    $env:DAKO_SHARED_SETTINGS = $previousOverlay
    Remove-Item -LiteralPath $profilePath -ErrorAction SilentlyContinue
}
