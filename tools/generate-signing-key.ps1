param(
    [string]$PublicKeyPath = "packaging/cosign.pub",
    [string]$PrivateKeyPath = "",
    [string]$CosignPath = "",
    [switch]$Force
)

# Generates the cosign signing identity used by the release pipelines.
#
# Runs on a maintainer machine only and is never called from CI: the private key has to leave the
# repository before the platform secrets are filled in, so the script refuses to write it anywhere
# inside the working tree. Only the public key is committed.
#
# Usage:
#   pwsh -NoProfile -File tools/generate-signing-key.ps1
#   pwsh -NoProfile -File tools/generate-signing-key.ps1 -PrivateKeyPath D:\secrets\cosign.key
#
# After it succeeds: commit the public key, then add COSIGN_PRIVATE_KEY (file contents) and
# COSIGN_PASSWORD (passphrase) to the secrets of every publishing platform.

$ErrorActionPreference = "Stop"

$root = Split-Path -Parent $PSScriptRoot
if (-not $PrivateKeyPath) {
    $PrivateKeyPath = Join-Path (Join-Path $HOME ".ollama-agent-signing") "cosign.key"
}

$publicFull = [System.IO.Path]::GetFullPath((Join-Path $root $PublicKeyPath))
$privateFull = [System.IO.Path]::GetFullPath($PrivateKeyPath)

# A private key inside the repository is the one failure mode that cannot be undone by rewriting
# history later: the secret would already be in every clone and fork.
$rootPrefix = $root.TrimEnd([System.IO.Path]::DirectorySeparatorChar) + [System.IO.Path]::DirectorySeparatorChar
if ($privateFull.StartsWith($rootPrefix, [System.StringComparison]::OrdinalIgnoreCase)) {
    Write-Error "Refusing to write the private key inside the repository: $privateFull. Choose a path outside the working tree."
    exit 1
}

if ((Test-Path $publicFull) -or (Test-Path $privateFull)) {
    if (-not $Force) {
        Write-Error "Target files already exist: $publicFull, $privateFull. Pass -Force to replace them."
        exit 1
    }
}

if (-not $CosignPath) {
    foreach ($candidate in @("cosign", "cosign.exe", (Join-Path ".cosign" "cosign"), (Join-Path ".cosign" "cosign.exe"))) {
        $command = Get-Command $candidate -ErrorAction SilentlyContinue
        if ($command) { $CosignPath = $command.Source; break }
    }

    # A locally installed binary keeps the platform in its name (cosign-windows-amd64.exe), so the
    # directory is searched before a 190 MB download is repeated.
    if (-not $CosignPath -and (Test-Path ".cosign")) {
        $installed = Get-ChildItem -Path (Join-Path ".cosign" "cosign*") -File -ErrorAction SilentlyContinue |
            Select-Object -First 1
        if ($installed) { $CosignPath = $installed.FullName }
    }

    if (-not $CosignPath) {
        Write-Host "cosign was not found on PATH; installing the pinned release."
        # The installer prints the binary path as the last line of stdout. The file name carries the
        # platform, so the path is taken from the installer instead of being guessed here.
        $installed = & sh (Join-Path $root "tools/install-cosign.sh") ".cosign" | Select-Object -Last 1
        if (-not $installed -or -not (Test-Path $installed)) {
            Write-Error "tools/install-cosign.sh did not produce a usable binary."
            exit 1
        }
        $CosignPath = (Resolve-Path $installed).Path
    }
}

$secure = Read-Host "Passphrase for the signing key" -AsSecureString
$bstr = [System.Runtime.InteropServices.Marshal]::SecureStringToBSTR($secure)
try {
    $password = [System.Runtime.InteropServices.Marshal]::PtrToStringAuto($bstr)
}
finally {
    [System.Runtime.InteropServices.Marshal]::ZeroFreeBSTR($bstr)
}

if (-not $password) {
    Write-Error "The passphrase must not be empty: an empty passphrase is the same as no key at all."
    exit 1
}

$env:COSIGN_PASSWORD = $password

New-Item -ItemType Directory -Force -Path (Split-Path $publicFull -Parent) | Out-Null
New-Item -ItemType Directory -Force -Path (Split-Path $privateFull -Parent) | Out-Null

$work = Join-Path ([System.IO.Path]::GetTempPath()) ("cosign-" + [System.Guid]::NewGuid().ToString("N"))
New-Item -ItemType Directory -Force -Path $work | Out-Null
Push-Location $work
try {
    $output = & $CosignPath generate-key-pair 2>&1
    foreach ($line in $output) { Write-Host $line }

    $generatedPrivate = Join-Path $work "cosign.key"
    $generatedPublic = Join-Path $work "cosign.pub"
    if (-not (Test-Path $generatedPrivate) -or -not (Test-Path $generatedPublic)) {
        Write-Error "cosign did not produce a key pair in $work"
        exit 1
    }

    # Round-trip check: a pair that cannot sign and verify is not a usable identity.
    $sample = Join-Path $work "sample.txt"
    Set-Content -Path $sample -Value "ollama-agent signing identity check" -Encoding utf8
    & $CosignPath sign-blob --yes --key $generatedPrivate --bundle (Join-Path $work "sample.sig") $sample 2>&1 | Out-Null
    if ($LASTEXITCODE -ne 0) { Write-Error "Generated key cannot sign"; exit 1 }

    $env:COSIGN_PASSWORD = ""
    & $CosignPath verify-blob --key $generatedPublic --bundle (Join-Path $work "sample.sig") $sample 2>&1 | Out-Null
    if ($LASTEXITCODE -ne 0) { Write-Error "Generated key cannot verify"; exit 1 }

    Move-Item -Force $generatedPrivate $privateFull
    Move-Item -Force $generatedPublic $publicFull

    if ($IsWindows -eq $false) {
        & chmod 600 $privateFull
    }
}
finally {
    Pop-Location
    Remove-Item -Recurse -Force $work -ErrorAction SilentlyContinue
    $env:COSIGN_PASSWORD = ""
}

Write-Host "Public key:  $publicFull"
Write-Host "Private key: $privateFull"
Write-Host ""
Write-Host "Next steps:"
Write-Host "  1. Commit the public key: git add $($PublicKeyPath -replace '\\', '/')"
Write-Host "  2. Add COSIGN_PRIVATE_KEY with the contents of $privateFull"
Write-Host "  3. Add COSIGN_PASSWORD with the passphrase"
Write-Host "  4. Back up the private key: losing it means re-issuing the signature identity"
