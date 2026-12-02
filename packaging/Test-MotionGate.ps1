[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$Summary,
    [string[]]$Scenario
)
$ErrorActionPreference = 'Stop'
$limits = Get-Content -LiteralPath (Join-Path $PSScriptRoot 'MotionGate.json') -Raw | ConvertFrom-Json
$runs = @(Import-Csv -LiteralPath $Summary)
if (!$Scenario) { $Scenario = @($limits.PSObject.Properties.Name) }

$failures = foreach ($case in $Scenario) {
    $limit = $limits.PSObject.Properties[$case]
    if (!$limit) { continue }
    $rows = @($runs | Where-Object Scenario -eq $case)
    if ($rows.Count -ne 1) { "$case requires exactly one summary row."; continue }
    foreach ($metric in $limit.Value.PSObject.Properties) {
        $field = $rows[0].PSObject.Properties[$metric.Name]
        $number = 0d
        if (!$field -or ![double]::TryParse($field.Value, [Globalization.NumberStyles]::Float,
                [Globalization.CultureInfo]::InvariantCulture, [ref]$number) -or
                [double]::IsInfinity($number) -or [double]::IsNaN($number) -or $number -lt 0) {
            "$case $($metric.Name) is unmeasured."
        }
        elseif ($number -gt $metric.Value) {
            "$case $($metric.Name) measured $number, limit $($metric.Value)."
        }
    }
}
if ($failures) { throw ($failures -join [Environment]::NewLine) }
Write-Output 'Motion gate passed for the requested scenarios.'
