[CmdletBinding()]
param([Parameter(Mandatory)][string]$Bench)
$ErrorActionPreference = 'Stop'
$Bench = (Resolve-Path -LiteralPath $Bench).Path
Add-Type -TypeDefinition @"
using System;
using System.Runtime.InteropServices;
public static class DakoCloakProbe
{
    [DllImport("dwmapi.dll")] public static extern int DwmSetWindowAttribute(IntPtr window, int attribute, ref int value, int length);
    [DllImport("dwmapi.dll")] public static extern int DwmGetWindowAttribute(IntPtr window, int attribute, out int value, int length);
}
"@
$ready = Join-Path $env:TEMP ('dako-cloak-' + [Guid]::NewGuid().ToString('N'))
$fixture = Start-Process -FilePath $Bench -ArgumentList @('windows', ('"{0}"' -f $ready)) -WindowStyle Hidden -PassThru
try {
    $until = [datetime]::UtcNow.AddSeconds(15)
    do {
        $fixture.Refresh()
        $handle = $fixture.MainWindowHandle
        if ($fixture.HasExited -or [datetime]::UtcNow -ge $until) { throw 'The Dako-owned test fixture did not open.' }
        if ($handle -ne [IntPtr]::Zero) { break }
        Start-Sleep -Milliseconds 50
    } while ($true)
    $before = 0
    $after = 0
    $readBefore = [DakoCloakProbe]::DwmGetWindowAttribute($handle, 14, [ref]$before, 4)
    if ($readBefore -lt 0 -or $before -ne 0) { throw 'The test window was not initially uncloaked.' }
    $enabled = 1
    $set = [DakoCloakProbe]::DwmSetWindowAttribute($handle, 13, [ref]$enabled, 4)
    try {
        $read = [DakoCloakProbe]::DwmGetWindowAttribute($handle, 14, [ref]$after, 4)
        [pscustomobject]@{ CrossProcessSetHResult = '0x{0:X8}' -f $set; ReadHResult = '0x{0:X8}' -f $read; CloakedAfter = $after }
    } finally {
        if ($set -ge 0) {
            $disabled = 0
            [void][DakoCloakProbe]::DwmSetWindowAttribute($handle, 13, [ref]$disabled, 4)
        }
    }
} finally {
    if (!$fixture.HasExited) { Stop-Process -Id $fixture.Id }
}
