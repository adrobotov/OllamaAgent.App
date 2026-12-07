[CmdletBinding()]
param(
    [string]$Project = "src/OllamaAgent.App/OllamaAgent.App.csproj",
    [string]$OutputDirectory = "artifacts/sbom",
    [string]$Format = "Json"
)

$ErrorActionPreference = "Stop"

New-Item -ItemType Directory -Force -Path $OutputDirectory | Out-Null

$toolInstalled = dotnet tool list --local | Select-String -Pattern "CycloneDX" -Quiet
if (-not $toolInstalled) {
    dotnet new tool-manifest --force | Out-Null
    dotnet tool install CycloneDX --local
}

$timestamp = Get-Date -Format "yyyyMMdd-HHmmss"
$outputPath = Join-Path $OutputDirectory "OllamaAgent-$timestamp.$($Format.ToLowerInvariant())"

dotnet CycloneDX $Project --format $Format --output $outputPath --force

if (-not (Test-Path $outputPath)) {
    throw "SBOM was not generated: $outputPath"
}

Write-Host "SBOM generated: $outputPath"
