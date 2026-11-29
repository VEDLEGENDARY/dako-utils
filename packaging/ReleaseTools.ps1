function Assert-Architecture([string]$Path, [string]$Target) {
    $reader = [IO.BinaryReader]::new([IO.File]::OpenRead($Path))
    try {
        if ($reader.ReadUInt16() -ne 0x5A4D) { throw 'Executable has no DOS signature.' }
        $reader.BaseStream.Position = 0x3C
        $offset = $reader.ReadInt32()
        if ($offset -lt 0x40 -or $offset -gt $reader.BaseStream.Length - 6) { throw 'Invalid PE header offset.' }
        $reader.BaseStream.Position = $offset
        if ($reader.ReadUInt32() -ne 0x00004550) { throw 'Executable has no PE signature.' }
        $expected = if ($Target -eq 'arm64') { 0xAA64 } else { 0x8664 }
        if ($reader.ReadUInt16() -ne $expected) { throw "Executable architecture does not match $Target." }
    } finally { $reader.Dispose() }
}

function Assert-SigningArguments([string]$Tool, [string]$Thumbprint, [uri]$Timestamp) {
    if (-not ($Tool -or $Thumbprint -or $Timestamp)) { return }
    if ([string]::IsNullOrWhiteSpace($Tool) -or $Thumbprint -notmatch '\A[0-9a-fA-F]{40}\z' -or -not $Timestamp) {
        throw 'Signing requires SignTool, a 40-digit hexadecimal certificate thumbprint, and TimestampUrl.'
    }
    if (-not $Timestamp.IsAbsoluteUri -or $Timestamp.Scheme -notin 'http','https' -or $Timestamp.UserInfo) {
        throw 'Signing requires an absolute HTTP or HTTPS timestamp URL without embedded credentials.'
    }
}

function Sign-ReleaseFile([string]$Path, [string]$Tool, [string]$Thumbprint, [uri]$Timestamp) {
    if (-not $Tool) { return }
    & $Tool sign /sha1 $Thumbprint /fd SHA256 /tr $Timestamp.AbsoluteUri /td SHA256 $Path
    if ($LASTEXITCODE -ne 0) { throw "SignTool signing failed with exit code $LASTEXITCODE." }
    & $Tool verify /pa /tw $Path
    if ($LASTEXITCODE -ne 0) { throw "SignTool verification failed with exit code $LASTEXITCODE." }
}
