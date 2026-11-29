[CmdletBinding()]
param(
    [ValidatePattern('^\d+\.\d+\.\d+$')][string]$Version = '0.1.16',
    [string]$DotNet = 'dotnet',
    [string]$Wix = 'wix',
    [ValidateSet('x64','arm64')][string[]]$Architecture = @('x64','arm64'),
    [string]$SignTool,
    [string]$CertificateThumbprint,
    [uri]$TimestampUrl,
    [uri]$ManifestBaseUrl,
    [uri]$ReleasePageUrl,
    [string]$PackageLicense
)

$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'ReleaseTools.ps1')
Assert-SigningArguments $SignTool $CertificateThumbprint $TimestampUrl
$parsedVersion = [version]$Version
if ($parsedVersion.Major -gt 255 -or $parsedVersion.Minor -gt 255 -or $parsedVersion.Build -gt 65535) {
    throw 'MSI version components must fit 255.255.65535.'
}
$Architecture = @($Architecture | Select-Object -Unique)
if ($Architecture.Count -eq 0) { throw 'Select at least one architecture.' }
$repo = Split-Path -Parent $PSScriptRoot
$artifacts = Join-Path $repo 'artifacts'
$publish = Join-Path $artifacts 'publish'
$release = Join-Path $artifacts 'release'
if ($ManifestBaseUrl -and (-not $ManifestBaseUrl.IsAbsoluteUri -or $ManifestBaseUrl.Scheme -ne 'https' -or
    $ManifestBaseUrl.Query -or $ManifestBaseUrl.Fragment -or $ManifestBaseUrl.UserInfo -or
    $PackageLicense -notmatch '^[^\p{Cc}]{3,512}$' -or $PackageLicense.Trim().Length -lt 3)) {
    throw 'Generating a WinGet manifest requires an absolute HTTPS release URL and a single-line package license.'
}
if ($ReleasePageUrl -and (-not $ReleasePageUrl.IsAbsoluteUri -or $ReleasePageUrl.Scheme -ne 'https' -or $ReleasePageUrl.UserInfo)) {
    throw 'The update feed requires an HTTPS release page without embedded credentials.'
}
New-Item -ItemType Directory -Force -Path $publish,$release | Out-Null

function Invoke-Checked([string]$Executable, [string[]]$Arguments) {
    & $Executable @Arguments
    if ($LASTEXITCODE -ne 0) { throw "$Executable returned $LASTEXITCODE." }
}

$staged = [System.Collections.Generic.List[object]]::new()
$checksum = Join-Path $release "Dako-$Version-SHA256.txt"
$checksumTemporary = Join-Path $release ('.Dako-' + [Guid]::NewGuid().ToString('N') + '.txt')
try {
    foreach ($arch in $Architecture) {
        $payload = Join-Path $publish "win-$arch"
        New-Item -ItemType Directory -Force -Path $payload | Out-Null
        Invoke-Checked $DotNet @('publish',(Join-Path $repo 'src/Dako/Dako.csproj'),'-c','Release','-r',"win-$arch",
            '--self-contained','true','-o',$payload,"-p:Version=$Version",'-p:PublishSingleFile=true',
            '-p:IncludeNativeLibrariesForSelfExtract=true','-p:DebugType=None','-p:DebugSymbols=false') | Out-Host
        $app = Join-Path $payload 'Dako.exe'
        Assert-Architecture $app $arch
        if ((Get-Item -LiteralPath $app).VersionInfo.FileVersion -ne "$parsedVersion.0") {
            throw "Executable version does not match $Version."
        }
        Sign-ReleaseFile $app $SignTool $CertificateThumbprint $TimestampUrl | Out-Host
        $installer = Join-Path $release "Dako-$Version-$arch.msi"
        $temporary = Join-Path $release ('.Dako-' + [Guid]::NewGuid().ToString('N') + '.msi')
        $staged.Add([pscustomobject]@{ Architecture = $arch; File = $installer; Temporary = $temporary; Hash = $null })
        Invoke-Checked $Wix @('build',(Join-Path $PSScriptRoot 'Dako.wxs'),'-arch',$arch,
            '-d',"Version=$Version",'-d',"Payload=$payload",'-pdbtype','none','-o',$temporary) | Out-Host
        Sign-ReleaseFile $temporary $SignTool $CertificateThumbprint $TimestampUrl | Out-Host
        $staged[$staged.Count - 1].Hash = (Get-FileHash -Algorithm SHA256 -LiteralPath $temporary).Hash
    }
    $checksumLines = foreach ($arch in 'x64','arm64') {
        $name = "Dako-$Version-$arch.msi"
        $built = $staged | Where-Object Architecture -eq $arch
        if ($built) {
            "$($built.Hash.ToLowerInvariant())  $name"
        }
        else {
            $existing = Join-Path $release $name
            if (Test-Path -LiteralPath $existing -PathType Leaf) {
                $hash = (Get-FileHash -Algorithm SHA256 -LiteralPath $existing).Hash
                "$($hash.ToLowerInvariant())  $name"
            }
        }
    }
    $checksumLines | Set-Content -Encoding ascii -LiteralPath $checksumTemporary
    foreach ($item in $staged) {
        Move-Item -LiteralPath $item.Temporary -Destination $item.File -Force
    }
    Move-Item -LiteralPath $checksumTemporary -Destination $checksum -Force
    $installers = $staged
} finally {
    foreach ($item in $staged) {
        if (Test-Path -LiteralPath $item.Temporary) { Remove-Item -LiteralPath $item.Temporary -Force }
    }
    if (Test-Path -LiteralPath $checksumTemporary) { Remove-Item -LiteralPath $checksumTemporary -Force }
}

$installers | Format-Table Architecture,File,Hash
if ($ReleasePageUrl) {
    $feed = @{ version = $Version; releasePage = $ReleasePageUrl.AbsoluteUri } | ConvertTo-Json
    [IO.File]::WriteAllText((Join-Path $release 'update.json'), $feed)
}
if ($ManifestBaseUrl) {
    $base = $ManifestBaseUrl.AbsoluteUri.TrimEnd('/')
    $license = $PackageLicense.Replace("'", "''")
    $manifest = Join-Path $release "winget/$Version"
    New-Item -ItemType Directory -Force -Path $manifest | Out-Null
    $package = @('PackageIdentifier: Dako.Dako', "PackageVersion: '$Version'")
    $schemaVersion = 'ManifestVersion: 1.6.0'
    $package + @('DefaultLocale: en-US', 'ManifestType: version', $schemaVersion) |
        Set-Content -Encoding utf8 (Join-Path $manifest 'Dako.Dako.yaml')
    $package + @(
        'PackageLocale: en-US'
        'Publisher: Dako'
        'PackageName: Dako'
        "License: '$license'"
        'ShortDescription: Local Windows desktop utilities with a Dynamic Island.'
        'ManifestType: defaultLocale'
        $schemaVersion
    ) | Set-Content -Encoding utf8 (Join-Path $manifest 'Dako.Dako.locale.en-US.yaml')
    $package + @(
        'Installers:'
        foreach ($installer in $installers) {
            "  - Architecture: $($installer.Architecture)"
            '    InstallerType: wix'
            '    Scope: user'
            $url = "$base/$([IO.Path]::GetFileName($installer.File))".Replace("'", "''")
            "    InstallerUrl: '$url'"
            "    InstallerSha256: $($installer.Hash)"
        }
        'ManifestType: installer'
        $schemaVersion
    ) | Set-Content -Encoding utf8 (Join-Path $manifest 'Dako.Dako.installer.yaml')
}
