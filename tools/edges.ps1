# Measures black mosaic padding along the left/right edges of a cached image. Output: tools\edges-out.txt
param([string]$Name = 'Galactic')
Add-Type -AssemblyName System.Drawing
$dir = Join-Path $env:LOCALAPPDATA 'RomanWallpaper\images'
& {
    $cat = Get-Content (Join-Path $env:LOCALAPPDATA 'RomanWallpaper\catalog.json') -Raw | ConvertFrom-Json
    foreach ($f in ($cat | Where-Object { $_.Title -match $Name -and $_.Approved } | ForEach-Object { Get-Item $_.File })) {
        $img = [Drawing.Image]::FromFile($f.FullName)
        "== $($f.Name)  $($img.Width)x$($img.Height)"
        $tw = 480; $th = [int][Math]::Round(480.0 * $img.Height / $img.Width)
        $b = New-Object Drawing.Bitmap $tw, $th
        $g = [Drawing.Graphics]::FromImage($b); $g.InterpolationMode = 'NearestNeighbor'; $g.DrawImage($img, 0, 0, $tw, $th); $g.Dispose()
        foreach ($t in 2, 8, 16, 24) {
            $cols = foreach ($x in 0..($tw - 1)) { $n = 0; for ($y = 0; $y -lt $th; $y++) { $c = $b.GetPixel($x, $y); if ($c.R -le $t -and $c.G -le $t -and $c.B -le $t) { $n++ } }; $n }
            $left = 0; while ($left -lt $tw -and $cols[$left] -gt 0) { $left++ }
            $right = 0; while ($right -lt $tw -and $cols[$tw - 1 - $right] -gt 0) { $right++ }
            "threshold <=$t : padded columns left $left, right $right (of $tw); total dark px $(($cols | Measure-Object -Sum).Sum)"
        }
        # what do the 'black' pixels look like? sample the left-most column
        $vals = for ($y = 0; $y -lt $th; $y += [Math]::Max(1, [int]($th / 12))) { $c = $b.GetPixel(1, $y); "$($c.R),$($c.G),$($c.B)" }
        "col1 samples: $($vals -join '  ')"
        $b.Dispose(); $img.Dispose()
    }
} *> (Join-Path $PSScriptRoot 'edges-out.txt')
