[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$PresentMon,
    [Parameter(Mandatory)][string]$Bench,
    [Parameter(Mandatory)][string]$Output
)
$ErrorActionPreference = 'Stop'
$Output = [IO.Path]::GetFullPath($Output)
New-Item -ItemType Directory -Path $Output -Force | Out-Null

$cases = foreach ($kind in @('separate', 'layered')) {
    $id = [Guid]::NewGuid()
    $ready = Join-Path $env:TEMP "dako-composition-$id"
    $log = $ready + '.log'
    $csv = Join-Path $Output "$kind.csv"
    if (Test-Path -LiteralPath $csv) { throw "Choose a fresh output path. $csv exists." }
    $record = [ordered]@{Host=$kind; Target='Failed'; HostBackdropHResult=''; AcrylicHResult='';
        Presents=0; P50ms=''; P95ms=''; P99ms=''; Dropped=''; CpuMs=''; WallMs=''; Error=''}
    $app = Start-Process -FilePath $Bench -ArgumentList @('composition',$kind,('"{0}"' -f $ready)) -RedirectStandardError $log -WindowStyle Hidden -PassThru
    try {
        $deadline = [datetime]::UtcNow.AddSeconds(15)
        while (!(Test-Path -LiteralPath $ready)) {
            $app.Refresh()
            if ($app.HasExited -or [datetime]::UtcNow -gt $deadline) {
                throw "Composition did not initialize. $(Get-Content -LiteralPath $log -TotalCount 1)"
            }
            Start-Sleep -Milliseconds 75
        }
        $parts = (Get-Content -LiteralPath $ready -Raw).Split(',')
        $record.HostBackdropHResult = $parts[2]
        $record.AcrylicHResult = $parts[3]
        $record.Target = 'Created'
        $app.Refresh()
        $start = $app.TotalProcessorTime.TotalMilliseconds
        $time = [Diagnostics.Stopwatch]::StartNew()
        & $PresentMon --process_id $app.Id --output_file $csv --v1_metrics --timed 28 --terminate_after_timed --no_console_stats | Out-Host
        $time.Stop()
        if ($LASTEXITCODE -ne 0) { throw "PresentMon failed with exit code $LASTEXITCODE." }
        $app.Refresh()
        $record.CpuMs = [Math]::Round($app.TotalProcessorTime.TotalMilliseconds - $start, 1)
        $record.WallMs = $time.ElapsedMilliseconds
        $deadline = [datetime]::UtcNow.AddSeconds(12)
        while (!(Test-Path -LiteralPath ($ready + '.done'))) {
            $app.Refresh()
            if ($app.HasExited -or [datetime]::UtcNow -gt $deadline) { throw 'The forty motion legs did not complete.' }
            Start-Sleep -Milliseconds 50
        }
        if (Test-Path -LiteralPath $csv) {
            $frames = @(Import-Csv -LiteralPath $csv)
            $record.Presents = $frames.Count
            $record.Dropped = @($frames | Where-Object Dropped -eq '1').Count
            $values = @($frames | Where-Object { [double]$_.msBetweenPresents -gt 0 } |
                ForEach-Object { [double]$_.msBetweenPresents } | Sort-Object)
            if ($values.Count) {
                $record.P50ms = $values[[int][Math]::Ceiling(.50 * $values.Count) - 1]
                $record.P95ms = $values[[int][Math]::Ceiling(.95 * $values.Count) - 1]
                $record.P99ms = $values[[int][Math]::Ceiling(.99 * $values.Count) - 1]
            }
        }
    }
    catch {
        $record.Error = [string]$_
        Write-Warning $record.Error
    }
    finally {
        if (!$app.HasExited) { Stop-Process -Id $app.Id -ErrorAction SilentlyContinue }
    }
    [pscustomobject]$record
}
$cases | Export-Csv -LiteralPath (Join-Path $Output 'summary.csv') -NoTypeInformation
$cases | Format-Table
