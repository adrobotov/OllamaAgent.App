param(
    [string]$Version = "",
    [int]$UnitCount = -1,
    [int]$AcceptanceCount = -1
)

# Keeps the numbers in the documentation tied to the tree they describe. The docs quote the commit
# they were measured at, so the commit is checked for reachability from HEAD rather than for
# equality: the commit that updates the docs cannot itself contain its own hash.
#
# Usage:
#   pwsh -NoProfile -File tools/verify-docs.ps1 -UnitCount 601 -AcceptanceCount 7
#
# Exit codes: 0 when every quoted number and commit agrees with the tree, 1 otherwise.

$ErrorActionPreference = "Stop"

$root = Split-Path -Parent $PSScriptRoot
$problems = New-Object System.Collections.ArrayList

function Add-Problem([string]$file, [int]$line, [string]$message) {
    [void]$problems.Add(("{0}:{1}: {2}" -f $file, $line, $message))
}

if (-not $Version) {
    $props = Get-Content (Join-Path $root "Directory.Build.props") -Raw -Encoding UTF8
    if ($props -match '<Version>([^<]+)</Version>') {
        $Version = $Matches[1].Trim()
    } else {
        Write-Error "Could not read <Version> from Directory.Build.props"
        exit 1
    }
}

$targets = @("ROADMAP.md", "TEST_COVERAGE_SUMMARY.md", "README.md")
$docsDir = Join-Path $root "docs"
if (Test-Path $docsDir) {
    # Only the top level: docs/superpowers holds plans and notes, not statements about the tree.
    Get-ChildItem $docsDir -Filter *.md -File | ForEach-Object { $targets += "docs/" + $_.Name }
}

$commitPattern = 'HEAD[^`\r\n]{0,12}`(?<value>[0-9a-f]{7,40})`'
$unitPatterns = @('(?i)(?<value>\d+)\s+unit', '(?i)Unit-тесты[^|\r\n]*\|\s*(?<value>\d+)')
$acceptancePatterns = @('(?i)(?<value>\d+)\s+acceptance', '(?i)Acceptance-тесты[^|\r\n]*\|\s*(?<value>\d+)')
$versionPattern = 'Текущая версия:\s*\*\*v?(?<value>\d+\.\d+\.\d+)\*\*'

# Any commit reachable from HEAD would satisfy a plain ancestry test, including commits from before
# the last release. Numbers are re-measured per release, so a quoted commit must also come after the
# commit that last changed the version: that is the point where every previous measurement expired.
# The search is by content (-S) rather than by file, because unrelated edits to the props file must
# not move the floor.
$versionFloor = ""
$floorOutput = & git -C $root log -1 --format=%H -S"<Version>$Version</Version>" -- Directory.Build.props
if ($LASTEXITCODE -eq 0 -and $floorOutput) { $versionFloor = ($floorOutput | Select-Object -First 1).ToString().Trim() }

$commits = New-Object System.Collections.ArrayList
$seenUnit = 0
$seenAcceptance = 0
$seenVersion = 0

foreach ($relative in $targets) {
    $full = Join-Path $root $relative
    if (-not (Test-Path $full)) { continue }

    $lines = @(Get-Content $full -Encoding UTF8)
    for ($index = 0; $index -lt $lines.Count; $index++) {
        $line = $lines[$index]
        $number = $index + 1

        foreach ($match in [regex]::Matches($line, $commitPattern)) {
            $sha = $match.Groups["value"].Value
            if (-not $commits.Contains($sha)) { [void]$commits.Add($sha) }
            & git -C $root merge-base --is-ancestor $sha HEAD 2>$null
            if ($LASTEXITCODE -ne 0) {
                Add-Problem $relative $number "commit '$sha' is not reachable from HEAD; re-measure the numbers and quote the commit they were measured at"
            }
            if ($versionFloor) {
                & git -C $root merge-base --is-ancestor $versionFloor $sha 2>$null
                if ($LASTEXITCODE -ne 0) {
                    Add-Problem $relative $number "commit '$sha' predates the last version bump ($($versionFloor.Substring(0, 7))); the quoted numbers are stale"
                }
            }
        }

        foreach ($pattern in $unitPatterns) {
            foreach ($match in [regex]::Matches($line, $pattern)) {
                $seenUnit++
                $value = [int]$match.Groups["value"].Value
                if ($UnitCount -ge 0 -and $value -ne $UnitCount) {
                    Add-Problem $relative $number "unit test count is $value, the tree has $UnitCount"
                }
            }
        }

        foreach ($pattern in $acceptancePatterns) {
            foreach ($match in [regex]::Matches($line, $pattern)) {
                $seenAcceptance++
                $value = [int]$match.Groups["value"].Value
                if ($AcceptanceCount -ge 0 -and $value -ne $AcceptanceCount) {
                    Add-Problem $relative $number "acceptance test count is $value, the tree has $AcceptanceCount"
                }
            }
        }

        foreach ($match in [regex]::Matches($line, $versionPattern)) {
            $seenVersion++
            $value = $match.Groups["value"].Value
            if ($value -ne $Version) {
                Add-Problem $relative $number "current version is $value, Directory.Build.props says $Version"
            }
        }
    }
}

if ($commits.Count -gt 1) {
    Add-Problem "docs" 0 ("documents quote different commits ({0}); they must describe one tree" -f ($commits -join ", "))
}

if ($UnitCount -ge 0 -and $seenUnit -eq 0) {
    Add-Problem "docs" 0 "no unit test count found in ROADMAP.md, TEST_COVERAGE_SUMMARY.md or README.md"
}

if ($AcceptanceCount -ge 0 -and $seenAcceptance -eq 0) {
    Add-Problem "docs" 0 "no acceptance test count found in ROADMAP.md, TEST_COVERAGE_SUMMARY.md or README.md"
}

if ($Version -and $seenVersion -eq 0) {
    Add-Problem "ROADMAP.md" 0 "no 'Текущая версия: **v$Version**' line found"
}

if ($problems.Count -gt 0) {
    Write-Host "Documentation disagrees with the tree:" -ForegroundColor Red
    foreach ($problem in $problems) { Write-Host "  $problem" }
    exit 1
}

$head = (& git -C $root rev-parse --short HEAD).Trim()
Write-Host "Documentation matches the tree at $head (version $Version, $UnitCount unit, $AcceptanceCount acceptance)."
exit 0
