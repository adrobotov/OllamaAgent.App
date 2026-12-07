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

# Extract hash from checksum file (format: "hash  filename" or just "hash")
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

    # Verify main assembly exists
    $mainDll = Join-Path $extractPath "OllamaAgent.App.dll"
    if (-not (Test-Path $mainDll)) {
        Write-Error "Main assembly not found in archive: $mainDll"
        exit 1
    }

    # Verify version
    $assembly = [System.Reflection.AssemblyName]::GetAssemblyName($mainDll)
    Write-Host "Smoke test passed: $($assembly.Name) v$($assembly.Version)"

    # Check for required runtime files
    $requiredFiles = @(
        "OllamaAgent.App.dll",
        "OllamaAgent.App.deps.json",
        "OllamaAgent.App.runtimeconfig.json"
    )

    foreach ($file in $requiredFiles) {
        $filePath = Join-Path $extractPath $file
        if (-not (Test-Path $filePath)) {
            Write-Error "Required file missing from archive: $file"
            exit 1
        }
    }

    Write-Host "All required files present in archive"
} finally {
    Remove-Item -Recurse -Force $extractPath -ErrorAction SilentlyContinue
}
