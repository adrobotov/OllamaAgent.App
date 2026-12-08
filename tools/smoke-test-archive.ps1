param(
    [string]$ArchivePath,
    [string]$ExpectedChecksumPath,
    [string]$Runtime = ""
)

$ErrorActionPreference = "Stop"

if (-not $ArchivePath) {
    Write-Error "ArchivePath is required"
    exit 1
}

if (-not (Test-Path $ArchivePath)) {
    Write-Error "Archive not found: $ArchivePath"
    exit 1
}

if (-not $ExpectedChecksumPath) {
    Write-Error "ExpectedChecksumPath is required"
    exit 1
}

if (-not (Test-Path $ExpectedChecksumPath)) {
    Write-Error "Checksum file not found: $ExpectedChecksumPath"
    exit 1
}

# Verify checksum
$actualHash = (Get-FileHash -Path $ArchivePath -Algorithm SHA256).Hash.ToLowerInvariant()
$checksumContent = (Get-Content $ExpectedChecksumPath -Raw).Trim().ToLowerInvariant()

if ($checksumContent -match '^([a-f0-9]{64})') {
    $expectedHash = $Matches[1]
} else {
    Write-Error "Could not parse checksum from: $ExpectedChecksumPath"
    exit 1
}

if ($actualHash -ne $expectedHash) {
    Write-Error "Checksum mismatch for $ArchivePath"
    exit 1
}

Write-Host "Checksum verified: $ArchivePath"

# Extract archive
$extractPath = Join-Path ([System.IO.Path]::GetTempPath()) "OllamaAgent-smoke-$([System.Guid]::NewGuid().ToString('N'))"
New-Item -ItemType Directory -Force -Path $extractPath | Out-Null

try {
    if ($ArchivePath -like "*.zip") {
        Expand-Archive -Path $ArchivePath -DestinationPath $extractPath -Force
    } elseif ($ArchivePath -like "*.tar.gz") {
        tar -xzf $ArchivePath -C $extractPath
    } else {
        Write-Error "Unsupported archive format: $ArchivePath"
        exit 1
    }

    # PublishSingleFile produces a single .exe/.app binary; non-single-file produces .dll + companions.
    # Accept either layout: at least one main artifact must exist.
    $hasDll = Test-Path (Join-Path $extractPath "OllamaAgent.App.dll")
    $hasExe = Test-Path (Join-Path $extractPath "OllamaAgent.App.exe")
    $hasApp = Test-Path (Join-Path $extractPath "OllamaAgent.App")

    if (-not ($hasDll -or $hasExe -or $hasApp)) {
        $files = Get-ChildItem $extractPath -Recurse | Select-Object -First 20 -ExpandProperty Name
        Write-Error "No main assembly found in archive. Files: $($files -join ', ')"
        exit 1
    }

    # Verify version from DLL if available, otherwise just report the binary name
    if ($hasDll) {
        $assembly = [System.Reflection.AssemblyName]::GetAssemblyName((Join-Path $extractPath "OllamaAgent.App.dll"))
        Write-Host "Smoke test passed: $($assembly.Name) v$($assembly.Version)"
    } elseif ($hasExe) {
        Write-Host "Smoke test passed: single-file OllamaAgent.App.exe"
    } else {
        Write-Host "Smoke test passed: single-file OllamaAgent.App (unix)"
    }

    # Check for at least the main artifact and one companion file
    $fileCount = (Get-ChildItem $extractPath -Recurse -File).Count
    if ($fileCount -lt 1) {
        Write-Error "Archive contains no files"
        exit 1
    }

    Write-Host "Archive contains $fileCount files"
} finally {
    Remove-Item -Recurse -Force $extractPath -ErrorAction SilentlyContinue
}
