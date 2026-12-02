[CmdletBinding()]
param([string]$DotNet = 'dotnet')
$ErrorActionPreference = 'Stop'
$previous = $env:DAKO_UPDATE_VISUALS
try {
    $env:DAKO_UPDATE_VISUALS = '1'
    $project = Join-Path (Split-Path -Parent $PSScriptRoot) 'tests/Dako.Tests/Dako.Tests.csproj'
    & $DotNet test $project -c Release -f net8.0-windows10.0.19041.0 --filter GalleryLoadsAndChangingThemesUpdatesItsSurface
    if ($LASTEXITCODE -ne 0) { throw "The visual baseline run failed ($LASTEXITCODE)." }
} finally {
    $env:DAKO_UPDATE_VISUALS = $previous
}
