param(
    [Parameter(Mandatory = $true)][string]$PublishDirectory,
    [Parameter(Mandatory = $true)][string]$ManifestPath,
    [Parameter(Mandatory = $true)][string]$IconPath,
    [Parameter(Mandatory = $true)][string]$Version,
    [Parameter(Mandatory = $true)][string]$OutputPath,
    [string]$MakeAppxPath = ""
)

# Stages a self-contained publish folder into an MSIX layout and packs it. The package is left
# unsigned: signing is a separate decision (docs/SIGNING.md), and an unsigned .msix still validates
# the manifest, the file layout and the tile assets through makeappx.

$ErrorActionPreference = "Stop"

foreach ($required in @($PublishDirectory, $ManifestPath, $IconPath)) {
    if (-not (Test-Path $required)) { Write-Error "Not found: $required"; exit 1 }
}

if (-not $MakeAppxPath) {
    # GitHub windows runners keep the SDK on PATH; a development machine usually does not, so the
    # Windows Kits folders are searched as well.
    $command = Get-Command makeappx.exe -ErrorAction SilentlyContinue
    if ($command) {
        $MakeAppxPath = $command.Source
    }
    else {
        $candidate = @(Get-ChildItem "${env:ProgramFiles(x86)}\Windows Kits\10\bin\*\x64\makeappx.exe" -ErrorAction SilentlyContinue |
            Sort-Object FullName -Descending) | Select-Object -First 1
        if (-not $candidate) {
            throw "makeappx.exe was not found. Install the Windows 10/11 SDK or pass -MakeAppxPath."
        }
        $MakeAppxPath = $candidate.FullName
    }
}
Write-Host "makeappx: $MakeAppxPath"

# The version has to be four parts with each of them at most 65535; the fourth is not in the props.
$parts = $Version.Split(".")
if ($parts.Count -ne 3) { Write-Error "Expected a three-part version, got '$Version'"; exit 1 }
$packageVersion = "$Version.0"

$staging = Join-Path ([System.IO.Path]::GetTempPath()) ("msix-" + [Guid]::NewGuid().ToString("N"))
New-Item -ItemType Directory -Force -Path $staging | Out-Null
try {
    Copy-Item (Join-Path $PublishDirectory "*") $staging -Recurse -Force

    $manifest = Get-Content $ManifestPath -Raw -Encoding UTF8
    if ($manifest -notmatch "__VERSION__") { Write-Error "$ManifestPath lost the __VERSION__ placeholder"; exit 1 }
    Set-Content -Path (Join-Path $staging "AppxManifest.xml") -Value $manifest.Replace("__VERSION__", $packageVersion) -Encoding UTF8

    # A PowerShell script call does not set $LASTEXITCODE, so the success flag is what carries here.
    & (Join-Path $PSScriptRoot "new-package-assets.ps1") -IconPath $IconPath -OutputDirectory (Join-Path $staging "Assets")
    if (-not $?) { Write-Error "Asset generation failed"; exit 1 }

    New-Item -ItemType Directory -Force -Path (Split-Path -Parent $OutputPath) | Out-Null
    if (Test-Path $OutputPath) { Remove-Item $OutputPath -Force }

    # /nv keeps makeappx from requiring a signature on the freshly packed container.
    & $MakeAppxPath pack /d $staging /p $OutputPath /nv /o
    if ($LASTEXITCODE -ne 0) { Write-Error "makeappx pack failed with $LASTEXITCODE"; exit 1 }

    $size = (Get-Item $OutputPath).Length
    Write-Host ("packed {0} ({1:N1} MB)" -f (Split-Path -Leaf $OutputPath), ($size / 1MB))
} finally {
    Remove-Item $staging -Recurse -Force -ErrorAction SilentlyContinue
}
