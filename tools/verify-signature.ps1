param(
    [Parameter(Mandatory = $true)][string]$BlobPath,
    [Parameter(Mandatory = $true)][string]$BundlePath,
    [string]$PublicKeyPath = "packaging/cosign.pub",
    [string]$CosignPath = ""
)

# Verifies one release file against its cosign bundle.
#
# Used in two places: the release pipelines check what they just signed before publishing, and users
# run the same command on a downloaded archive (see docs/SIGNING.md). Keeping one implementation means
# the project cannot ship with a signature its own verification path rejects.

$ErrorActionPreference = "Stop"

if (-not (Test-Path $BlobPath)) { Write-Error "Blob not found: $BlobPath"; exit 1 }
if (-not (Test-Path $BundlePath)) { Write-Error "Signature bundle not found: $BundlePath"; exit 1 }
if (-not (Test-Path $PublicKeyPath)) { Write-Error "Public key not found: $PublicKeyPath"; exit 1 }

if (-not $CosignPath) {
    # COSIGN_BIN is what the pipelines export after installing the pinned release; it keeps one
    # variable name for both the signing and the verification half of the same step.
    if ($env:COSIGN_BIN) {
        $CosignPath = $env:COSIGN_BIN
    }
    else {
        $candidates = @("cosign", "cosign.exe", (Join-Path ".cosign" "cosign"), (Join-Path ".cosign" "cosign.exe"))
        foreach ($candidate in $candidates) {
            $command = Get-Command $candidate -ErrorAction SilentlyContinue
            if ($command) { $CosignPath = $command.Source; break }
        }

        # A locally installed binary keeps the platform in its name (cosign-windows-amd64.exe), so the
        # directory is searched rather than one guessed file name.
        if (-not $CosignPath -and (Test-Path ".cosign")) {
            $installed = Get-ChildItem -Path (Join-Path ".cosign" "cosign*") -File -ErrorAction SilentlyContinue |
                Select-Object -First 1
            if ($installed) { $CosignPath = $installed.FullName }
        }
    }
    if (-not $CosignPath) {
        Write-Error "cosign is not on PATH and was not passed with -CosignPath. Run tools/install-cosign.sh first."
        exit 1
    }
}

$output = & $CosignPath verify-blob --key $PublicKeyPath --bundle $BundlePath $BlobPath 2>&1
$exit = $LASTEXITCODE
foreach ($line in $output) { Write-Host $line }

if ($exit -ne 0) {
    Write-Error "Signature verification failed for $BlobPath"
    exit 1
}

Write-Host "Signature verified: $BlobPath"
