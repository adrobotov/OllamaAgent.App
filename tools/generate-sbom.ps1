param(
    [string]$Project = "src/OllamaAgent.App/OllamaAgent.App.csproj",
    [string]$OutputDirectory = "artifacts/sbom",
    [string]$Format = "Json"
)

$ErrorActionPreference = "Stop"

New-Item -ItemType Directory -Force -Path $OutputDirectory | Out-Null

# Install CycloneDX tool if not already present. The install needs nuget.org and a runner's network can
# drop the TLS handshake, so it is retried. Native command failures do not stop the script on their own,
# so the exit code is checked explicitly: without the tool the later calls would only report
# "command not found" and hide the real cause.
$installed = dotnet tool list --local 2>&1 | Select-String -Pattern "CycloneDX" -Quiet
if (-not $installed) {
    dotnet new tool-manifest --force 2>&1 | Out-Null
    $installed = $false
    for ($attempt = 1; $attempt -le 3 -and -not $installed; $attempt++) {
        $installOutput = dotnet tool install CycloneDX --local 2>&1
        if ($LASTEXITCODE -eq 0) {
            $installed = $true
        } else {
            Write-Host "CycloneDX install attempt $attempt failed:"
            $installOutput | ForEach-Object { Write-Host "  $_" }
            if ($attempt -lt 3) { Start-Sleep -Seconds 5 }
        }
    }
    if (-not $installed) {
        Write-Error "CycloneDX tool could not be installed; SBOM was not generated."
        exit 1
    }
}

$timestamp = Get-Date -Format "yyyyMMdd-HHmmss"
$ext = if ($Format -eq "Xml") { "xml" } else { "json" }
$fileName = "OllamaAgent-$timestamp.$ext"
$projectPath = (Resolve-Path $Project).Path
$outputDirPath = (Resolve-Path $OutputDirectory).Path
$outputPath = Join-Path $outputDirPath $fileName

# CycloneDX 6.x treats --output as a directory and --filename as the file inside it; passing a file path
# to --output makes it create a directory with that name and put bom.json inside.
& dotnet CycloneDX $projectPath --output-format $Format --output $outputDirPath --filename $fileName 2>&1

if (-not (Test-Path $outputPath)) {
    Write-Error "SBOM was not generated. Expected: $outputPath"
    exit 1
}

Write-Host "SBOM generated: $outputPath"
