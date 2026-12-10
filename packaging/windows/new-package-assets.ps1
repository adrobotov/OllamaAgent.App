param(
    [Parameter(Mandatory = $true)][string]$IconPath,
    [Parameter(Mandatory = $true)][string]$OutputDirectory
)

# MSIX refuses to pack when a manifest references a logo that is not in the package. The repository
# keeps a single 256x256 source icon, so the four tiles the manifest points at are generated here
# instead of committing four more binaries.

$ErrorActionPreference = "Stop"

if (-not (Test-Path $IconPath)) { Write-Error "Icon not found: $IconPath"; exit 1 }
New-Item -ItemType Directory -Force -Path $OutputDirectory | Out-Null

Add-Type -AssemblyName System.Drawing

$source = [System.Drawing.Image]::FromFile((Resolve-Path $IconPath))
try {
    function New-Logo([string]$name, [int]$width, [int]$height) {
        $bitmap = New-Object System.Drawing.Bitmap($width, $height)
        try {
            $graphics = [System.Drawing.Graphics]::FromImage($bitmap)
            try {
                $graphics.InterpolationMode = [System.Drawing.Drawing2D.InterpolationMode]::HighQualityBicubic
                $graphics.SmoothingMode = [System.Drawing.Drawing2D.SmoothingMode]::HighQuality
                $graphics.PixelOffsetMode = [System.Drawing.Drawing2D.PixelOffsetMode]::HighQuality
                # Non-square tiles keep the icon square and centered rather than stretched.
                $side = [Math]::Min($width, $height)
                $left = [int](($width - $side) / 2)
                $top = [int](($height - $side) / 2)
                $graphics.DrawImage($source, $left, $top, $side, $side)
            } finally {
                $graphics.Dispose()
            }
            $target = Join-Path $OutputDirectory $name
            $bitmap.Save($target, [System.Drawing.Imaging.ImageFormat]::Png)
            Write-Host "generated $name ($width x $height)"
        } finally {
            $bitmap.Dispose()
        }
    }

    New-Logo "Square44x44Logo.png" 44 44
    New-Logo "Square150x150Logo.png" 150 150
    New-Logo "Wide310x150Logo.png" 310 150
    New-Logo "StoreLogo.png" 50 50
} finally {
    $source.Dispose()
}
