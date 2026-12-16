# Downloads the conversion engines that ship inside CONVER (all legal open-source builds).
$ErrorActionPreference = 'Stop'
$root = Join-Path (Get-Location) 'engines'
$dl = Join-Path (Get-Location) 'dl'
New-Item -ItemType Directory -Force $root, $dl | Out-Null

function Unzip($zip, $dest) { if ($zip -like '*.7z') { 7z x $zip "-o$dest" -y | Out-Null } else { Expand-Archive $zip -DestinationPath $dest -Force } }

# FFmpeg — BtbN builds (GPL, shared): x264, x265, SVT-AV1, libvpx, libaom, Opus, LAME, Vorbis, Theora, OpenCORE-AMR, NVENC/QSV/AMF
gh release download latest -R BtbN/FFmpeg-Builds -p 'ffmpeg-master-latest-win64-gpl-shared.zip' -D $dl --clobber
Unzip "$dl/ffmpeg-master-latest-win64-gpl-shared.zip" "$dl/ff"
Move-Item "$dl/ff/ffmpeg-master-latest-win64-gpl-shared" "$root/ffmpeg"

# ImageMagick portable (Q16 HDRI x64): HEIC/AVIF (libheif), JPEG 2000, RAW (libraw), WEBP, PSD, DDS, TGA
$im = $null
try {
  gh release download -R ImageMagick/ImageMagick -p '*portable-Q16-HDRI-x64.7z' -D $dl --clobber
  $im = Get-ChildItem $dl -Filter '*portable-Q16-HDRI-x64.7z' | Select-Object -First 1
} catch { Write-Host "GitHub release of ImageMagick has no portable build, trying imagemagick.org" }
if (-not $im) {
  $page = (Invoke-WebRequest 'https://imagemagick.org/archive/binaries/' -UseBasicParsing).Content
  $name = ([regex]::Matches($page, 'ImageMagick-7[\d\.\-]+-portable-Q16-HDRI-x64\.7z') | ForEach-Object Value | Sort-Object -Unique | Select-Object -Last 1)
  Invoke-WebRequest "https://imagemagick.org/archive/binaries/$name" -OutFile "$dl/$name"
  $im = Get-Item "$dl/$name"
}
Unzip $im.FullName "$root/imagemagick"
$sub = Get-ChildItem "$root/imagemagick" -Directory | Where-Object { Test-Path (Join-Path $_.FullName 'magick.exe') } | Select-Object -First 1
if ($sub -and -not (Test-Path "$root/imagemagick/magick.exe")) { Get-ChildItem $sub.FullName | Move-Item -Destination "$root/imagemagick"; Remove-Item $sub.FullName -Recurse }

# Pandoc
gh release download -R jgm/pandoc -p 'pandoc-*-windows-x86_64.zip' -D $dl --clobber
Unzip (Get-ChildItem $dl -Filter 'pandoc-*-windows-x86_64.zip' | Select-Object -First 1).FullName "$dl/pd"
Move-Item (Get-ChildItem "$dl/pd" -Directory | Select-Object -First 1).FullName "$root/pandoc"

# Poppler (pdftoppm, pdftotext, pdftohtml)
gh release download -R oschwartz10612/poppler-windows -p 'Release-*.zip' -D $dl --clobber
Unzip (Get-ChildItem $dl -Filter 'Release-*.zip' | Select-Object -First 1).FullName "$dl/pp"
Move-Item (Get-ChildItem "$dl/pp" -Directory | Select-Object -First 1).FullName "$root/poppler"

# licenses
New-Item -ItemType Directory -Force "$root/licenses" | Out-Null
"FFmpeg: GPL v3 (BtbN build) https://ffmpeg.org/legal.html`nImageMagick: ImageMagick License (Apache-2.0 style) https://imagemagick.org/script/license.php`nPandoc: GPL v2+ https://pandoc.org`nPoppler: GPL v2 https://poppler.freedesktop.org`nLibreOffice (устанавливается отдельно): MPL 2.0`nCalibre (устанавливается отдельно): GPL v3" | Out-File "$root/licenses/ENGINES.txt" -Encoding utf8

Get-ChildItem $root -Recurse -Include ffmpeg.exe, ffprobe.exe, magick.exe, pandoc.exe, pdftoppm.exe | Select-Object FullName, Length | Format-Table -AutoSize
