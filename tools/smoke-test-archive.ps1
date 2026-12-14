param(
    [string]$ArchivePath,
    [string]$ExpectedChecksumPath,
    [string]$SignaturePath = "",
    [string]$CosignPath = "",
    [string]$Runtime = ""
)

$ErrorActionPreference = "Stop"

if (-not $ArchivePath) { Write-Error "ArchivePath is required"; exit 1 }
if (-not (Test-Path $ArchivePath)) { Write-Error "Archive not found: $ArchivePath"; exit 1 }
if (-not $ExpectedChecksumPath) { Write-Error "ExpectedChecksumPath is required"; exit 1 }
if (-not (Test-Path $ExpectedChecksumPath)) { Write-Error "Checksum file not found: $ExpectedChecksumPath"; exit 1 }

# Verify checksum
$actualHash = (Get-FileHash -Path $ArchivePath -Algorithm SHA256).Hash.ToLowerInvariant()
$checksumContent = (Get-Content $ExpectedChecksumPath -Raw).Trim().ToLowerInvariant()

if ($checksumContent -match '^([a-f0-9]{64})') {
    $expectedHash = $Matches[1]
} else {
    Write-Error "Could not parse checksum from: $ExpectedChecksumPath"; exit 1
}

if ($actualHash -ne $expectedHash) {
    Write-Error "Checksum mismatch for $ArchivePath"; exit 1
}

Write-Host "Checksum verified: $ArchivePath"

# The checksum proves the bytes survived the upload; only the signature proves who produced them.
# It runs before extraction, so an archive that cannot be vouched for is never unpacked.
if (-not $SignaturePath) {
    $auto = "$ArchivePath.sigstore.json"
    if (Test-Path $auto) { $SignaturePath = $auto }
}
if ($SignaturePath) {
    $verify = Join-Path $PSScriptRoot "verify-signature.ps1"
    $verifyArguments = @("-NoProfile", "-File", $verify, "-BlobPath", $ArchivePath, "-BundlePath", $SignaturePath)
    if ($CosignPath) { $verifyArguments += @("-CosignPath", $CosignPath) }
    & pwsh @verifyArguments
    if ($LASTEXITCODE -ne 0) { Write-Error "Signature verification failed for $ArchivePath"; exit 1 }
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
        Write-Error "Unsupported archive format: $ArchivePath"; exit 1
    }

    # The archive may contain a nested directory (e.g. publish/win-x64/).
    # Search recursively for the main assembly.
    $mainAssembly = Get-ChildItem $extractPath -Recurse -File | Where-Object {
        $_.Name -match '^OllamaAgent\.App\.(dll|exe)$' -or $_.Name -eq 'OllamaAgent.App'
    } | Select-Object -First 1

    if (-not $mainAssembly) {
        $files = Get-ChildItem $extractPath -Recurse -File | Select-Object -First 20 -ExpandProperty Name
        Write-Error "No main assembly found in archive. Files: $($files -join ', ')"; exit 1
    }

    Write-Host "Found main assembly: $($mainAssembly.FullName)"

    # Verify version from DLL if available
    if ($mainAssembly.Name -match '\.dll$') {
        $assembly = [System.Reflection.AssemblyName]::GetAssemblyName($mainAssembly.FullName)
        Write-Host "Smoke test passed: $($assembly.Name) v$($assembly.Version)"
    } else {
        Write-Host "Smoke test passed: $($mainAssembly.Name)"
    }

    $fileCount = (Get-ChildItem $extractPath -Recurse -File).Count
    if ($fileCount -lt 1) { Write-Error "Archive contains no files"; exit 1 }
    Write-Host "Archive contains $fileCount files"
} finally {
    Remove-Item -Recurse -Force $extractPath -ErrorAction SilentlyContinue
}
