[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$Bench,
    [Parameter(Mandatory)][string]$DakoDll,
    [Parameter(Mandatory)][string]$Output,
    [switch]$Gate
)

$ErrorActionPreference = 'Stop'
$Bench = (Resolve-Path -LiteralPath $Bench).Path
$DakoDll = (Resolve-Path -LiteralPath $DakoDll).Path
$Output = [IO.Path]::GetFullPath($Output)
if (Test-Path -LiteralPath $Output) { throw 'Use a new output directory.' }
New-Item -ItemType Directory -Path $Output | Out-Null
$fixture = Join-Path $env:TEMP ('dako-command-' + [Guid]::NewGuid())

function Measure-Summons($mode, $sample) {
    $file = Join-Path $Output "$mode-$sample.csv"
    $profile = Join-Path $fixture "$mode-$sample"
    $arguments = @(('"{0}"' -f $DakoDll), "command-$mode", ('"{0}"' -f $file), ('"{0}"' -f $profile))
    $process = Start-Process -FilePath $Bench -ArgumentList $arguments -WindowStyle Hidden -PassThru
    if (!$process.WaitForExit(180000)) {
        Stop-Process -Id $process.Id
        throw "The $mode probe timed out."
    }
    if ($process.ExitCode -ne 0) { throw "The $mode probe failed ($($process.ExitCode))." }
    Import-Csv -LiteralPath $file
}

$summary = foreach ($mode in 'cold', 'warm') {
    $samples = if ($mode -eq 'cold') { @(1..20 | ForEach-Object { Measure-Summons $mode $_ }) }
        else { @(Measure-Summons $mode 1) }
    $values = @($samples | Where-Object FocusMs -ne 'NaN' | ForEach-Object { [double]$_.FocusMs } | Sort-Object)
    if ($samples.Count -ne 20 -or $values.Count -ne 20) { throw "$mode did not produce 20 focus measurements." }
    [pscustomobject]@{ Scenario = "command-$mode"; Samples = $values.Count; CommandFocusP95Ms = $values[18] }
}
$summary | Export-Csv -LiteralPath (Join-Path $Output 'summary.csv') -NoTypeInformation
$summary
if ($Gate) { & (Join-Path $PSScriptRoot 'Test-MotionGate.ps1') -Summary (Join-Path $Output 'summary.csv') -Scenario command-cold,command-warm }
