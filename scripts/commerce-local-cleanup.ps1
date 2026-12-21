function Test-CommerceHostSpace {
    if ([Environment]::OSVersion.Platform -ne 'Win32NT') { return }
    $free = [IO.DriveInfo]::new('C').AvailableFreeSpace
    Write-Host ('Windows C: free space: {0:N2} GiB' -f ($free / 1GB))
    if ($free -lt 20000000000L) { Write-Warning 'Windows C: has less than 20 GB free. WSL builds also use Windows storage.' }
}

function Assert-CommerceLocalPath([string]$Path) {
    $item = Get-Item -LiteralPath $Path -Force -ErrorAction SilentlyContinue
    $cursor = [IO.Path]::GetFullPath($Path)
    while ($cursor) {
        $ancestor = Get-Item -LiteralPath $cursor -Force -ErrorAction SilentlyContinue
        if ($ancestor -and ($ancestor.Attributes -band [IO.FileAttributes]::ReparsePoint)) {
            throw "Generated storage path contains a link: $cursor"
        }
        $cursor = [IO.Path]::GetDirectoryName($cursor)
    }
    return $item
}

function Open-CommerceBuildLock([string]$Root) {
    $storage = Join-Path $Root '.artifacts'
    [void](Assert-CommerceLocalPath $storage)
    New-Item -ItemType Directory -Path $storage -Force | Out-Null
    # An exclusive FileStream uses flock on Linux. Keep this path and inode shared with WSL preparation.
    $path = Join-Path $storage '.commerce-wsl.lock'
    [void](Assert-CommerceLocalPath $path)
    try {
        return [IO.File]::Open($path, 'OpenOrCreate', 'ReadWrite', 'None')
    } catch [IO.IOException] {
        throw "Cannot acquire the local commerce build lock at $path. Check for an active build or a storage error."
    }
}

function Remove-CommerceLocalTree([IO.FileSystemInfo]$Item) {
    $bytes = 0L
    if ($Item -is [IO.DirectoryInfo]) {
        if (!($Item.Attributes -band [IO.FileAttributes]::ReparsePoint)) {
            foreach ($child in $Item.EnumerateFileSystemInfos()) { $bytes += Remove-CommerceLocalTree $child }
        }
    } elseif (!($Item.Attributes -band [IO.FileAttributes]::ReparsePoint)) {
        $bytes = $Item.Length
    }
    $Item.Delete()
    return $bytes
}

# Call only with explicit generated child names inside the caller's locked workspace.
function Remove-CommerceGenerated([string]$Root, [string[]]$Names) {
    if (!(Assert-CommerceLocalPath $Root)) { throw "Generated storage root missing: $Root" }
    $size = 0L
    foreach ($name in $Names) {
        if ($name -cnotmatch '^[A-Za-z0-9][A-Za-z0-9._-]*$') { throw "Expected a generated child name: $name" }
        $item = Assert-CommerceLocalPath (Join-Path $Root $name)
        if (!$item) { continue }
        $size += Remove-CommerceLocalTree $item
    }
    Write-Host ('Local cleanup removed {0:N0} bytes of generated files from {1}' -f $size,$Root)
}
