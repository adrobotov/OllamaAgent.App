param([string]$CoverageDir = "coverage", [string]$SourceRoot = "src\OllamaAgent.App")

$latest = Get-ChildItem -Path $CoverageDir -Recurse -Filter coverage.cobertura.xml | Sort-Object LastWriteTime -Descending | Select-Object -First 1
[xml]$x = Get-Content $latest.FullName

$outFile = Join-Path $env:TEMP "uncovered-lines.txt"
$sb = New-Object System.Text.StringBuilder

foreach ($pkg in $x.coverage.packages.package) {
    foreach ($cls in $pkg.classes.class) {
        $uncovered = @($cls.lines.line | Where-Object { [int]$_.hits -eq 0 } | ForEach-Object { [int]$_.number })
        if ($uncovered.Count -eq 0) { continue }
        $srcPath = Join-Path $SourceRoot $cls.filename
        [void]$sb.AppendLine("=== $($cls.filename) (uncovered: $($uncovered.Count)) ===")
        if (Test-Path $srcPath) {
            $lines = Get-Content $srcPath
            # group consecutive ranges
            $sorted = $uncovered | Sort-Object
            $ranges = @()
            $start = $sorted[0]; $prev = $sorted[0]
            foreach ($n in $sorted[1..($sorted.Count-1)]) {
                if ($n -eq $prev + 1) { $prev = $n } else { $ranges += ,@($start, $prev); $start = $n; $prev = $n }
            }
            $ranges += ,@($start, $prev)
            foreach ($r in $ranges) {
                [void]$sb.AppendLine(("L{0}-{1}" -f $r[0], $r[1]))
                foreach ($n in $r[0]..$r[1]) {
                    [void]$sb.AppendLine(("  {0,4}: {1}" -f $n, $lines[$n-1]))
                }
            }
        } else {
            [void]$sb.AppendLine("  (source not found: $srcPath)")
        }
    }
}
$sb.ToString() | Set-Content -Encoding UTF8 $outFile
Write-Host "Written to $outFile"
