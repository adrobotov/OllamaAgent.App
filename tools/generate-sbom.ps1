param(
    [string]$Project = "src/OllamaAgent.App/OllamaAgent.App.csproj",
    [string]$OutputDirectory = "artifacts/sbom",
    [string]$Format = "Json"
)

$ErrorActionPreference = "Stop"

New-Item -ItemType Directory -Force -Path $OutputDirectory | Out-Null

# Install CycloneDX tool if not already present
$installed = dotnet tool list --local 2>&1 | Select-String -Pattern "CycloneDX" -Quiet
if (-not $installed) {
    dotnet new tool-manifest --force 2>&1 | Out-Null
    dotnet tool install CycloneDX --local
}

$timestamp = Get-Date -Format "yyyyMMdd-HHmmss"
$ext = if ($Format -eq "Json") { "json" } elseif ($Format -eq "Xml") { "xml" } else { "json" }
$outputPath = Join-Path $OutputDirectory "OllamaAgent-$timestamp.$ext"

# CycloneDX 6.x uses positional args: dotnet CycloneDX <project> --output <file>
# Try v6 syntax first, fall back to older syntax
$exitCode = 0
Push-Location (Split-Path $Project -Parent | Split-Path -Parent | Split-Path -Parent)
try {
    # CycloneDX 6.x: --output-format or -o
    & dotnet CycloneDX $Project --output-format $Format --output $outputPath 2>&1
    if ($LASTEXITCODE -ne 0) {
        # Fallback: older CycloneDX syntax
        & dotnet CycloneDX $Project --format $Format --output $outputPath 2>&1
        $exitCode = $LASTEXITCODE
    }
} finally {
    Pop-Location
}

if (-not (Test-Path $outputPath)) {
    # Last resort: try without --output, redirect stdout
    $stdout = & dotnet CycloneDX $Project 2>&1
    if ($LASTEXITCODE -eq 0 -and $stdout) {
        $stdout | Out-File -FilePath $outputPath -Encoding utf8
    }
}

if (-not (Test-Path $outputPath)) {
    Write-Error "SBOM was not generated. Expected: $outputPath"
    exit 1
}

Write-Host "SBOM generated: $outputPath"
