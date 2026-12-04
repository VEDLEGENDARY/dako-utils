[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$Bench,
    [Parameter(Mandatory)][string]$Before,
    [Parameter(Mandatory)][string]$After,
    [Parameter(Mandatory)][string]$Output,
    [ValidateSet('cleanup','display-controls','disk-images','media-tools','package-manager','scratchpad','file-shelf','port-manager','quit-apps','keep-awake','clipboard-history','cleaning-mode','quit-protection','screenshot-editor','command-shortcuts','radial-profiles','settings-app-switcher','settings-clipboard-history','settings-file-shelf','settings-command-bar','settings-radial-menu','settings-dynamic-island','settings-auto-quit','settings-connected-devices','settings-window-layout','settings-bluetooth-sleep','settings-volume-mixer','settings-system-monitor','settings-input-controls','settings-text-snippets','capture-qr','capture-color','capture-text','recording-support','updates','first-run')]
    [string[]]$View = @('cleanup','display-controls','disk-images','media-tools','package-manager','scratchpad','file-shelf','port-manager','quit-apps','keep-awake','clipboard-history','cleaning-mode','quit-protection','screenshot-editor','command-shortcuts','radial-profiles')
)

$ErrorActionPreference = 'Stop'
$Bench = (Resolve-Path -LiteralPath $Bench).Path
$Before = (Resolve-Path -LiteralPath $Before).Path
$After = (Resolve-Path -LiteralPath $After).Path
$Output = [IO.Path]::GetFullPath($Output)
if (Test-Path -LiteralPath $Output) { throw 'Use a fresh output directory.' }
New-Item -ItemType Directory -Path $Output | Out-Null
$temp = Join-Path $env:TEMP ('dako-uia-' + [Guid]::NewGuid())
$uia = Join-Path $PSScriptRoot 'Export-UtilityAutomation.ps1'

function Export-Fixture($Dll, $Id, $Phase) {
    $profile = Join-Path $temp "$Phase-$Id"
    $ready = Join-Path $Output "$Phase-$Id.ready"
    $log = Join-Path $Output "$Phase-$Id.error.log"
    $dest = Join-Path $Output "$Phase-$Id.json"
    $args = @(('"{0}"' -f $Dll), "utility-$Id", ('"{0}"' -f $ready), ('"{0}"' -f $profile))
    $process = Start-Process -FilePath $Bench -ArgumentList $args -RedirectStandardError $log -WindowStyle Hidden -PassThru
    try {
        $until = [datetime]::UtcNow.AddSeconds(15)
        while (!(Test-Path -LiteralPath $ready)) {
            $process.Refresh()
            if ($process.HasExited -or [datetime]::UtcNow -gt $until) { throw "Fixture did not open $Id ($Phase). Inspect $log." }
            Start-Sleep -Milliseconds 50
        }
        $title = Get-Content -LiteralPath $ready -Raw
        & "$env:SystemRoot/System32/WindowsPowerShell/v1.0/powershell.exe" -NoProfile -File $uia -ProcessId $process.Id -Output $dest -Title $title
        if ($LASTEXITCODE -ne 0) { throw "The UI Automation dump failed for $Id ($Phase)." }
        Get-Content -LiteralPath $dest -Raw | ConvertFrom-Json
    } finally {
        if (!$process.HasExited) { Stop-Process -Id $process.Id }
    }
}

function Expand-Tree($Nodes, [string]$Parent = '') {
    foreach ($node in $Nodes) {
        $signature = "$($node.ControlType):$($node.Name)"
        if ($node.KeyboardFocusable) {
            [pscustomobject]@{ Path = "$Parent/$signature"; Name = $node.Name; ControlType = $node.ControlType; AccessKey = $node.AccessKey; AcceleratorKey = $node.AcceleratorKey }
        }
        Expand-Tree $node.Children "$Parent/$signature"
    }
}

$results = foreach ($id in $View) {
    try {
        $left = Export-Fixture $Before $id 'before'
        $right = Export-Fixture $After $id 'after'
        $beforeFocus = @(Expand-Tree $left)
        $afterFocus = @(Expand-Tree $right)
        $equal = (ConvertTo-Json -InputObject $beforeFocus -Depth 5 -Compress) -ceq (ConvertTo-Json -InputObject $afterFocus -Depth 5 -Compress)
        [pscustomobject]@{ View = $id; BeforeKeyboardControls = $beforeFocus.Count; AfterKeyboardControls = $afterFocus.Count;
            KeyboardTreeEqual = $equal; Error = '' }
    } catch {
        [pscustomobject]@{ View = $id; BeforeKeyboardControls = $null; AfterKeyboardControls = $null;
            KeyboardTreeEqual = $false; Error = $_.Exception.Message }
    }
}
$results | Export-Csv -LiteralPath (Join-Path $Output 'summary.csv') -NoTypeInformation
$results
if ($results.Error -ne '') { throw 'One or more fixture comparisons could not be completed.' }
