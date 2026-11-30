$ErrorActionPreference = 'Stop'
$taskRoot = $PSScriptRoot
$buildDirectory = Join-Path $taskRoot 'build'
New-Item -ItemType Directory -Path $buildDirectory -Force | Out-Null
Add-Type -AssemblyName System.Drawing
Add-Type -AssemblyName System.IO.Compression.FileSystem
$logo = [System.Drawing.Image]::FromFile((Join-Path $taskRoot 'web\img\auteco-racers-personal.jpeg'))
$iconImages = @()
foreach ($size in @(16,24,32,48,64,128,256)) {
    $bitmap = New-Object System.Drawing.Bitmap $size,$size
    $graphics = [System.Drawing.Graphics]::FromImage($bitmap)
    $graphics.InterpolationMode = [System.Drawing.Drawing2D.InterpolationMode]::HighQualityBicubic
    $graphics.PixelOffsetMode = [System.Drawing.Drawing2D.PixelOffsetMode]::HighQuality
    $graphics.DrawImage($logo,0,0,$size,$size)
    $memory = New-Object System.IO.MemoryStream
    $bitmap.Save($memory,[System.Drawing.Imaging.ImageFormat]::Png)
    $iconImages += [pscustomobject]@{Size=$size;Bytes=$memory.ToArray()}
    $memory.Dispose(); $graphics.Dispose(); $bitmap.Dispose()
}
$logo.Dispose()
$writer = New-Object System.IO.BinaryWriter ([System.IO.File]::Create((Join-Path $buildDirectory 'juego.ico')))
$writer.Write([uint16]0); $writer.Write([uint16]1); $writer.Write([uint16]$iconImages.Count)
$offset = 6 + 16 * $iconImages.Count
foreach ($entry in $iconImages) {
    $dimension = if ($entry.Size -eq 256) { 0 } else { $entry.Size }
    $writer.Write([byte]$dimension); $writer.Write([byte]$dimension); $writer.Write([byte]0); $writer.Write([byte]0)
    $writer.Write([uint16]1); $writer.Write([uint16]32); $writer.Write([uint32]$entry.Bytes.Length); $writer.Write([uint32]$offset)
    $offset += $entry.Bytes.Length
}
foreach ($entry in $iconImages) { $writer.Write([byte[]]$entry.Bytes) }
$writer.Dispose()
$archivePath = Join-Path $buildDirectory 'web.zip'
if (Test-Path -LiteralPath $archivePath) { Move-Item -LiteralPath $archivePath -Destination (Join-Path $buildDirectory ('web-anterior-' + (Get-Date -Format 'yyyyMMdd-HHmmss-ffff') + '.zip')) }
[System.IO.Compression.ZipFile]::CreateFromDirectory((Join-Path $taskRoot 'web'),$archivePath,[System.IO.Compression.CompressionLevel]::Optimal,$false)
Push-Location $taskRoot
try {
    dotnet publish .\native\AutecoRacersPortable.csproj -c Release -o .\dist --nologo
    if ($LASTEXITCODE -ne 0) { throw 'La compilación falló.' }
    Get-FileHash -Algorithm SHA256 -LiteralPath '.\dist\Auteco Racers Portable.exe'
} finally { Pop-Location }
