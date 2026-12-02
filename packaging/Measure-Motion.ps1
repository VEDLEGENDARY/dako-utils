[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$PresentMon,
    [Parameter(Mandatory)][string]$Bench,
    [Parameter(Mandatory)][string]$DakoDll,
    [Parameter(Mandatory)][string]$Output,
    [switch]$Gate,
    [ValidateSet('island','music','switcher','command','radial','split','sheen','sheen-control')][string[]]$Scenario =
        @('island','music','switcher','command','radial')
)
$ErrorActionPreference = 'Stop'
$PresentMon = (Resolve-Path -LiteralPath $PresentMon).Path
$Bench = (Resolve-Path -LiteralPath $Bench).Path
$DakoDll = (Resolve-Path -LiteralPath $DakoDll).Path
$Output = [IO.Path]::GetFullPath($Output)
New-Item -ItemType Directory -Path $Output -Force | Out-Null
$run = Join-Path $env:TEMP ('dako-motion-' + [Guid]::NewGuid())
New-Item -ItemType Directory -Path $run | Out-Null
$durations = @{ island = 26; music = 62; switcher = 4; command = 4; radial = 4; split = 62; sheen = 6; 'sheen-control' = 6 }

function Wait-ForReady($Process, $Path) {
    $until = [DateTime]::UtcNow.AddSeconds(20)
    while (![IO.File]::Exists($Path)) {
        $Process.Refresh()
        if ($Process.HasExited) { throw "Motion fixture exited ($($Process.ExitCode)) before $Path." }
        if ([DateTime]::UtcNow -ge $until) { throw "Motion fixture did not create $Path." }
        Start-Sleep -Milliseconds 50
    }
}

function Percentile($Values, [double]$Fraction) {
    if ($Values.Count -gt 0) { $Values[[int][Math]::Max(0,[Math]::Ceiling($Values.Count * $Fraction) - 1)] }
}

$summary = foreach ($case in $Scenario) {
    $fixture = $null
    $app = $null
    $ready = Join-Path $run "$case.ready"
    $csv = Join-Path $Output "$case.csv"
    if (Test-Path -LiteralPath $csv) { throw "Choose a new output path. $csv exists." }
    try {
        if ($case -eq 'switcher') {
            $fixtureReady = Join-Path $run 'windows.ready'
            $fixture = Start-Process -FilePath $Bench -ArgumentList @('windows', ('"{0}"' -f $fixtureReady)) -WindowStyle Hidden -PassThru
            Wait-ForReady $fixture $fixtureReady
        }
        $stdout = Join-Path $run "$case.log"
        $stderr = Join-Path $run "$case.error.log"
        $app = Start-Process -FilePath $Bench -ArgumentList @(('"{0}"' -f $DakoDll), $case,
            ('"{0}"' -f $ready), ('"{0}"' -f (Join-Path $run $case))) -WindowStyle Hidden -PassThru -RedirectStandardOutput $stdout -RedirectStandardError $stderr
        Wait-ForReady $app $ready
        $app.Refresh()
        $cpuStart = $app.TotalProcessorTime.TotalMilliseconds
        $elapsed = [Diagnostics.Stopwatch]::StartNew()
        & $PresentMon --process_id $app.Id --output_file $csv --v1_metrics --timed $durations[$case] --terminate_after_timed --no_console_stats | Out-Host
        if ($LASTEXITCODE -ne 0) { throw "PresentMon failed ($LASTEXITCODE)." }
        $elapsed.Stop()
        $app.Refresh()
        $cpu = $app.TotalProcessorTime.TotalMilliseconds - $cpuStart
        Wait-ForReady $app ($ready + '.done')
        $renderPath = Join-Path $Output "$case.wpf.csv"
        Copy-Item -LiteralPath ($ready + '.wpf.csv') -Destination $renderPath
        $render = @(Import-Csv -LiteralPath $renderPath)
        if (Test-Path -LiteralPath ($ready + '.memory.csv')) {
            Copy-Item -LiteralPath ($ready + '.memory.csv') -Destination (Join-Path $Output "$case.memory.csv")
        }
        $renderTimes = @($render | Select-Object -Skip 1 | ForEach-Object { [double]$_.CallbackDeltaMs } | Sort-Object)
        $frames = if (Test-Path -LiteralPath $csv) { @(Import-Csv -LiteralPath $csv) }
        if (!$frames) { Write-Warning "PresentMon produced no process presents for $case." }
        $target = @($frames | Where-Object ProcessID -eq $app.Id)
        $appFrames = @($target | Where-Object { [double]$_.MsBetweenPresents -gt 0 })
        $values = @($appFrames | ForEach-Object { [double]$_.MsBetweenPresents } | Sort-Object)
        $phases = if (Test-Path -LiteralPath ($ready + '.phases')) {
            (Get-Content -LiteralPath ($ready + '.phases') -Raw).Split(',')
        } else { @('', '', '') }
        [pscustomobject]@{
            Scenario = $case
            Frames = $target.Count
            P50ms = Percentile $values .50
            P95ms = Percentile $values .95
            P99ms = Percentile $values .99
            Dropped = if ($target.Count) { @($target | Where-Object Dropped -eq '1').Count }
            WpfCallbacks = $render.Count
            WpfP50ms = Percentile $renderTimes .50
            WpfP95ms = Percentile $renderTimes .95
            WpfP99ms = Percentile $renderTimes .99
            LayoutNotifications = ($render | Measure-Object -Property LayoutNotifications -Sum).Sum
            IslandPlateSizeChanges = Get-Content -LiteralPath ($ready + '.size') -Raw
            RadialDispatchToHighlightMs = if (Test-Path -LiteralPath ($ready + '.latency')) {
                Get-Content -LiteralPath ($ready + '.latency') -Raw
            }
            CommandFocusReadyMs = if (Test-Path -LiteralPath ($ready + '.usable')) {
                Get-Content -LiteralPath ($ready + '.usable') -Raw
            }
            CommandConstructMs = $phases[0]
            CommandConfigureMs = $phases[1]
            CommandPresentMs = $phases[2]
            CpuMs = [Math]::Round($cpu,1)
            WallMs = $elapsed.ElapsedMilliseconds
        }
    }
    catch {
        if ($stderr -and (Test-Path -LiteralPath $stderr)) { Get-Content -LiteralPath $stderr | Out-Host }
        Write-Warning $_
    }
    finally {
        foreach ($process in @($app, $fixture)) {
            if ($process -and !$process.HasExited) { Stop-Process -Id $process.Id -ErrorAction SilentlyContinue }
        }
    }
}
if (!$summary) { throw "No captures completed. Fixture logs are in $run." }
$summary | Export-Csv -LiteralPath (Join-Path $Output 'summary.csv') -NoTypeInformation
$summary | Format-Table
if ($Gate) {
    & (Join-Path $PSScriptRoot 'Test-MotionGate.ps1') -Summary (Join-Path $Output 'summary.csv') -Scenario $Scenario
}
