[CmdletBinding()]
param(
    [Parameter(Mandatory = true)]
    [string]$ArchivePath,
    [Parameter(Mandatory = true)]
    [string]$ExpectedChecksumPath,
    [string]$Runtime = ""
)

$ErrorActionPreference = "Stop"

if (-not (Test-Path $ArchivePath)) {
    throw "Archive not found: $ArchivePath"
}

if (-not (Test-Path $ExpectedChecksumPath)) {
    throw "Checksum file not found: $ExpectedChecksumPath"
}

# Verify checksum if possible
if (Get-Command Get-FileHash -ErrorAction SilentlyContinue) {
    $actualHash = (Get-FileHash -Path $ArchivePath -Algorithm SHA256).Hash.ToLowerInvariant()
    $expectedHash = (Get-Content $ExpectedChecksumPath -Raw).Trim().ToLowerInvariant()
    
    # Extract just the hash from the checksum file (format: "hash  filename")
    if ($expectedHash -match '^([a-f0-9]{64})') {
        $expectedHash = $Matches[1]
    }
    
    if ($actualHash -ne $expectedHash) {
        throw "Checksum mismatch for $ArchivePath"
    }
    Write-Host "Checksum verified: $ArchivePath"
}

# Extract archive
$extractPath = Join-Path ([System.IO.Path]::GetTempPath()) "OllamaAgent-smoke-$([System.Guid]::NewGuid().ToString('N'))"
New-Item -ItemType Directory -Force -Path $extractPath | Out-Null

try {
    if ($ArchivePath -like "*.zip") {
        Expand-Archive -Path $ArchivePath -DestinationPath $extractPath -Force
    } elseif ($ArchivePath -like "*.tar.gz") {
        tar -xzf $ArchivePath -C $extractPath
    } else {
        throw "Unsupported archive format: $ArchivePath"
    }

    # Verify main assembly exists
    $mainDll = Join-Path $extractPath "OllamaAgent.App.dll"
    if (-not (Test-Path $mainDll)) {
        throw "Main assembly not found in archive: $mainDll"
    }

    # Verify version file or assembly version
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
            throw "Required file missing from archive: $file"
        }
    }

    Write-Host "All required files present in archive"
} finally {
    Remove-Item -Recurse -Force $extractPath -ErrorAction SilentlyContinue
}
