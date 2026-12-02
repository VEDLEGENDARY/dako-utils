[CmdletBinding()]
param(
    [Parameter(Mandatory)][int]$ProcessId,
    [Parameter(Mandatory)][string]$Output,
    [string[]]$Title,
    [ValidateRange(1, 64)][int]$MaxDepth = 32
)
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName UIAutomationClient, UIAutomationTypes
$walker = [Windows.Automation.TreeWalker]::ControlViewWalker
$parent = [Windows.Automation.AutomationElement]::RootElement

function Export-Node([Windows.Automation.AutomationElement]$Element, [int]$Depth) {
    $properties = $Element.Current
    $children = @()
    if ($Depth -lt $MaxDepth) {
        $children = @(
            for ($child = $walker.GetFirstChild($Element); $null -ne $child; $child = $walker.GetNextSibling($child)) {
                try { Export-Node $child ($Depth + 1) }
                catch [Windows.Automation.ElementNotAvailableException] { }
            }
        )
    }
    [pscustomobject][ordered]@{
        Name = $properties.Name
        AutomationId = $properties.AutomationId
        ControlType = $properties.ControlType.ProgrammaticName
        KeyboardFocusable = $properties.IsKeyboardFocusable
        Enabled = $properties.IsEnabled
        AccessKey = $properties.AccessKey
        AcceleratorKey = $properties.AcceleratorKey
        Patterns = @($Element.GetSupportedPatterns() | ForEach-Object ProgrammaticName | Sort-Object)
        Children = $children
    }
}

$matchProcess = [Windows.Automation.PropertyCondition]::new(
    [Windows.Automation.AutomationElement]::ProcessIdProperty, $ProcessId)
$windows = @($parent.FindAll([Windows.Automation.TreeScope]::Children, $matchProcess) |
    Where-Object { !$_.Current.IsOffscreen -and (!$Title -or $_.Current.Name -in $Title) } |
    Sort-Object { $_.Current.Name })
if (!$windows) { throw 'No matching visible utility windows were found.' }
$trees = @($windows | ForEach-Object { Export-Node $_ 0 })
ConvertTo-Json -InputObject $trees -Depth 100 | Set-Content -LiteralPath $Output -Encoding utf8
