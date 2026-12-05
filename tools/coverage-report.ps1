param([string]$CoverageDir = "coverage")

$latest = Get-ChildItem -Path $CoverageDir -Recurse -Filter coverage.cobertura.xml | Sort-Object LastWriteTime -Descending | Select-Object -First 1
if (-not $latest) { Write-Error "No coverage report found"; exit 1 }
Write-Host "Report: $($latest.FullName)"

[xml]$x = Get-Content $latest.FullName
$rows = @()
foreach ($pkg in $x.coverage.packages.package) {
    foreach ($cls in $pkg.classes.class) {
        $uncovered = @($cls.lines.line | Where-Object { [int]$_.hits -eq 0 })
        $total = @($cls.lines.line).Count
        $rows += [PSCustomObject]@{
            File     = $cls.filename
            LineRate = [math]::Round([double]$cls.'line-rate' * 100, 1)
            Uncovered = $uncovered.Count
            Total    = $total
            Branch   = [math]::Round([double]$cls.'branch-rate' * 100, 1)
        }
    }
}

$rows | Sort-Object LineRate | Format-Table -AutoSize

$totalLines = ($rows | Measure-Object -Property Total -Sum).Sum
$uncLines = ($rows | Measure-Object -Property Uncovered -Sum).Sum
Write-Host ("TOTAL: {0}% line coverage ({1}/{2} lines uncovered)" -f [math]::Round(100 - (100*$uncLines/$totalLines),1), $uncLines, $totalLines)
