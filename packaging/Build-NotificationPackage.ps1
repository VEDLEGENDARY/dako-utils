[CmdletBinding()]
param(
    [Parameter(Mandatory)][ValidateNotNullOrEmpty()][string]$Publisher,
    [ValidateSet('x64','arm64')][string]$Architecture = 'x64',
    [ValidatePattern('^\d+\.\d+\.\d+$')][string]$Version = '0.1.16',
    [string]$MakeAppx = 'MakeAppx.exe',
    [string]$SignTool,
    [string]$CertificateThumbprint,
    [uri]$TimestampUrl
)

$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'ReleaseTools.ps1')
Assert-SigningArguments $SignTool $CertificateThumbprint $TimestampUrl
$root = Split-Path -Parent $PSScriptRoot
$app = Get-Item -LiteralPath (Join-Path $root "artifacts/publish/win-$Architecture/Dako.exe")
Assert-Architecture $app.FullName $Architecture
$packageVersion = "$([version]$Version).0"
if ($app.VersionInfo.FileVersion -ne $packageVersion) {
    throw "Run Build-Release.ps1 for $Version and $Architecture before packaging."
}

[xml]$manifest = @'
<Package xmlns="http://schemas.microsoft.com/appx/manifest/foundation/windows10"
         xmlns:uap="http://schemas.microsoft.com/appx/manifest/uap/windows10"
         xmlns:uap3="http://schemas.microsoft.com/appx/manifest/uap/windows10/3"
         xmlns:uap10="http://schemas.microsoft.com/appx/manifest/uap/windows10/10"
         xmlns:rescap="http://schemas.microsoft.com/appx/manifest/foundation/windows10/restrictedcapabilities"
         IgnorableNamespaces="uap uap3 uap10 rescap">
  <Identity Name="Dako.Dako" />
  <Properties>
    <DisplayName>Dako</DisplayName>
    <PublisherDisplayName>Dako</PublisherDisplayName>
    <Logo>StoreLogo.png</Logo>
  </Properties>
  <Dependencies>
    <TargetDeviceFamily Name="Windows.Desktop" MinVersion="10.0.19045.0" MaxVersionTested="10.0.26100.0" />
  </Dependencies>
  <Resources><Resource Language="en-US" /></Resources>
  <Applications>
    <Application Id="Dako" Executable="Dako.exe" EntryPoint="Windows.FullTrustApplication" uap10:Parameters="--settings">
      <uap:VisualElements DisplayName="Dako" Description="Desktop utilities and Dynamic Island"
                          BackgroundColor="transparent" Square150x150Logo="Square150.png" Square44x44Logo="Square44.png" />
    </Application>
  </Applications>
  <Capabilities>
    <uap3:Capability Name="userNotificationListener" />
    <rescap:Capability Name="runFullTrust" />
  </Capabilities>
</Package>
'@
$manifest.Package.Identity.SetAttribute('Publisher', $Publisher)
$manifest.Package.Identity.SetAttribute('Version', $packageVersion)
$manifest.Package.Identity.SetAttribute('ProcessorArchitecture', $Architecture)

$release = Join-Path $root 'artifacts/release'
New-Item -ItemType Directory -Force -Path $release | Out-Null
$output = Join-Path $release "Dako-$Version-$Architecture-notifications.msix"
$stage = Join-Path $release ('.Dako-notifications-' + [Guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path $stage | Out-Null
$manifestPath = Join-Path $stage 'AppxManifest.xml'
$mapping = Join-Path $stage 'mapping.txt'
$temporary = Join-Path $stage 'Dako.msix'
$logos = [ordered]@{ 'StoreLogo.png' = 50; 'Square150.png' = 150; 'Square44.png' = 44 }
try {
    $manifest.Save($manifestPath)
    Add-Type -AssemblyName System.Drawing
    foreach ($name in $logos.Keys) {
        $size = $logos[$name]
        $bitmap = [Drawing.Bitmap]::new($size, $size)
        try {
            $graphics = [Drawing.Graphics]::FromImage($bitmap)
            try {
                $graphics.DrawIcon([Drawing.SystemIcons]::Application, [Drawing.Rectangle]::new(0, 0, $size, $size))
            } finally { $graphics.Dispose() }
            $bitmap.Save((Join-Path $stage $name), [Drawing.Imaging.ImageFormat]::Png)
        } finally { $bitmap.Dispose() }
    }
    @(
        '[Files]'
        '"' + $manifestPath + '" "AppxManifest.xml"'
        '"' + $app.FullName + '" "Dako.exe"'
        foreach ($name in $logos.Keys) { '"' + (Join-Path $stage $name) + '" "' + $name + '"' }
    ) | Set-Content -Encoding Unicode -LiteralPath $mapping
    & $MakeAppx pack /o /f $mapping /p $temporary
    if ($LASTEXITCODE -ne 0) { throw "MakeAppx returned $LASTEXITCODE." }
    Sign-ReleaseFile $temporary $SignTool $CertificateThumbprint $TimestampUrl | Out-Host
    Move-Item -LiteralPath $temporary -Destination $output -Force
    Get-Item -LiteralPath $output
} finally {
    $files = @($manifestPath, $mapping, $temporary) + @($logos.Keys | ForEach-Object { Join-Path $stage $_ })
    foreach ($file in $files) {
        if (Test-Path -LiteralPath $file) { Remove-Item -LiteralPath $file -Force }
    }
    [IO.Directory]::Delete($stage)
}
