# Generates src/LlamaTree/app.ico (and app.png) from docs/brand/LlamaTree-Terminal-Icon.svg, the orange framed
# prompt, which stays clear at every size (the full llama icon, LlamaTree-Icon.svg, blurs when small).
# Microsoft Edge renders the SVG once at 1024 px; each icon size is scaled down from that. The ICO holds PNG entries
# (16-256 px), which Windows has read since Vista.
# It also writes installer/macos/LlamaTree.icns, the Mac app's icon: the same drawing a little smaller, since macOS
# draws icons within an 824 px body on a 1024 px canvas, in PNG entries (16-1024 px), which macOS has read since 10.7.
# And the same icon with a pink frame (the colour of a session asking you something), which the taskbar or Dock icon
# flashes to while one is: app-asking.ico (Windows), app-asking.png (Linux) and app-asking-mac.png (the Dock, drawn
# as the .icns is).
param(
    [string]$Svg = "$PSScriptRoot\..\docs\brand\LlamaTree-Terminal-Icon.svg",
    [string]$Out = "$PSScriptRoot\..\src\LlamaTree\app.ico",
    [string]$Png = "$PSScriptRoot\..\src\LlamaTree\app.png",
    [string]$Icns = "$PSScriptRoot\..\installer\macos\LlamaTree.icns",
    [string]$AskingColor = '#f472b6'
)
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Drawing

$edge = @(
    "${env:ProgramFiles(x86)}\Microsoft\Edge\Application\msedge.exe",
    "$env:ProgramFiles\Microsoft\Edge\Application\msedge.exe"
) | Where-Object { Test-Path $_ } | Select-Object -First 1
if (-not $edge) { throw 'Microsoft Edge not found: it renders the SVG.' }

$work = Join-Path ([IO.Path]::GetTempPath()) ("llamatree-icon-" + [guid]::NewGuid().ToString('N').Substring(0, 8))
New-Item -ItemType Directory $work | Out-Null
try {
    # Render: a page holding just the image, screenshotted on a transparent background.
    function Get-Rendered([string]$svgText, [string]$name) {
        $data = [Convert]::ToBase64String([Text.Encoding]::UTF8.GetBytes($svgText))
        $page = Join-Path $work "$name.html"
        Set-Content $page "<html><body style=`"margin:0;background:transparent`"><img src=`"data:image/svg+xml;base64,$data`" style=`"display:block;width:1024px;height:1024px`"></body></html>"
        $big = Join-Path $work "$name.png"
        & $edge --headless=new --disable-gpu --hide-scrollbars --default-background-color=00000000 `
            --window-size=1024,1024 "--user-data-dir=$work\profile" "--screenshot=$big" ([Uri]$page).AbsoluteUri 2>$null | Out-Null
        for ($i = 0; $i -lt 50 -and -not (Test-Path $big); $i++) { Start-Sleep -Milliseconds 200 }
        if (-not (Test-Path $big)) { throw "Edge did not render $name." }
        [System.Drawing.Bitmap]::FromFile($big)
    }

    # $fill: how much of the square the drawing takes, centred.
    function Get-Scaled($source, [int]$size, [double]$fill = 1) {
        $bmp = [System.Drawing.Bitmap]::new($size, $size, [System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
        $g = [System.Drawing.Graphics]::FromImage($bmp)
        $g.InterpolationMode = 'HighQualityBicubic'
        $g.PixelOffsetMode = 'HighQuality'
        $g.CompositingQuality = 'HighQuality'
        $g.Clear([System.Drawing.Color]::Transparent)
        $drawn = $size * $fill
        $g.DrawImage($source, [single](($size - $drawn) / 2), [single](($size - $drawn) / 2), [single]$drawn, [single]$drawn)
        $g.Dispose()
        $ms = [IO.MemoryStream]::new()
        $bmp.Save($ms, [System.Drawing.Imaging.ImageFormat]::Png)
        $bmp.Dispose()
        , $ms.ToArray()
    }

    # ICONDIR, one ICONDIRENTRY per size, then the PNGs. Writes the ICO and the 256 px PNG.
    $sizes = 16, 20, 24, 32, 40, 48, 64, 128, 256
    function Write-Icon($source, [string]$icoPath, [string]$pngPath) {
        $images = $sizes | ForEach-Object { , (Get-Scaled $source $_) }
        [IO.File]::WriteAllBytes($pngPath, $images[-1])
        $ico = [IO.MemoryStream]::new()
        $w = [IO.BinaryWriter]::new($ico)
        $w.Write([UInt16]0); $w.Write([UInt16]1); $w.Write([UInt16]$sizes.Count)
        $offset = 6 + 16 * $sizes.Count
        for ($i = 0; $i -lt $sizes.Count; $i++) {
            $s = $sizes[$i]; $len = $images[$i].Length
            $w.Write([byte]($s % 256)); $w.Write([byte]($s % 256))   # 256 is written as 0
            $w.Write([byte]0); $w.Write([byte]0)
            $w.Write([UInt16]1); $w.Write([UInt16]32)
            $w.Write([UInt32]$len); $w.Write([UInt32]$offset)
            $offset += $len
        }
        foreach ($img in $images) { $w.Write($img) }
        $w.Flush()
        [IO.File]::WriteAllBytes($icoPath, $ico.ToArray())
    }

    $svgText = [IO.File]::ReadAllText((Resolve-Path $Svg))
    $source = Get-Rendered $svgText 'icon'
    Write-Icon $source $Out $Png

    # The frame's outer edge spans 116 of the SVG's 128 units; on a Mac it spans 824 of 1024 px.
    $macFill = (824 / 1024) / (116 / 128)
    # ICNS: "icns" and the file's length, then per image its type, its length (with those 8 bytes) and the PNG; big-endian.
    $types = [ordered]@{ icp4 = 16; icp5 = 32; ic11 = 32; ic12 = 64; ic07 = 128; ic13 = 256; ic08 = 256; ic14 = 512; ic09 = 512; ic10 = 1024 }
    function Get-BigEndian([int]$n) { $b = [BitConverter]::GetBytes([UInt32]$n); [Array]::Reverse($b); , $b }
    $entries = [IO.MemoryStream]::new()
    foreach ($type in $types.Keys) {
        $img = Get-Scaled $source $types[$type] $macFill
        $entries.Write([Text.Encoding]::ASCII.GetBytes($type), 0, 4)
        $entries.Write((Get-BigEndian ($img.Length + 8)), 0, 4)
        $entries.Write($img, 0, $img.Length)
    }
    $icnsData = [IO.MemoryStream]::new()
    $icnsData.Write([Text.Encoding]::ASCII.GetBytes('icns'), 0, 4)
    $icnsData.Write((Get-BigEndian ($entries.Length + 8)), 0, 4)
    $entries.WriteTo($icnsData)
    $Icns = [IO.Path]::GetFullPath($Icns)
    New-Item -ItemType Directory -Force (Split-Path $Icns) | Out-Null
    [IO.File]::WriteAllBytes($Icns, $icnsData.ToArray())
    $source.Dispose()

    # The asking icon: the frame's stroke in the asking colour.
    $frame = [regex]::Match($svgText, '<rect[^>]*stroke="(#[0-9a-fA-F]{6})"').Groups[1].Value
    if (-not $frame) { throw "Found no frame colour in $Svg." }
    $asking = Get-Rendered ($svgText.Replace("stroke=`"$frame`"", "stroke=`"$AskingColor`"")) 'asking'
    $dir = Split-Path ([IO.Path]::GetFullPath($Out))
    Write-Icon $asking (Join-Path $dir 'app-asking.ico') (Join-Path $dir 'app-asking.png')
    [IO.File]::WriteAllBytes((Join-Path $dir 'app-asking-mac.png'), (Get-Scaled $asking 512 $macFill))
    $asking.Dispose()

    Write-Host "Wrote $Out ($($sizes -join ', ') px), $Png, $Icns and the asking icons in $dir"
}
finally {
    Remove-Item $work -Recurse -Force -ErrorAction SilentlyContinue
}
