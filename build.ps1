$ErrorActionPreference = 'Stop'
$taskRoot = $PSScriptRoot
$buildDirectory = Join-Path $taskRoot 'build'
New-Item -ItemType Directory -Path $buildDirectory -Force | Out-Null
Add-Type -AssemblyName System.Drawing
Add-Type -AssemblyName System.IO.Compression.FileSystem
$iconPng = New-Object System.Drawing.Bitmap 256,256
$graphics = [System.Drawing.Graphics]::FromImage($iconPng)
$graphics.Clear([System.Drawing.Color]::FromArgb(8,21,46))
$graphics.SmoothingMode = [System.Drawing.Drawing2D.SmoothingMode]::AntiAlias
$yellow = New-Object System.Drawing.SolidBrush ([System.Drawing.Color]::FromArgb(255,209,38))
$graphics.FillRectangle($yellow,105,20,46,216)
$motorPath = Join-Path $taskRoot 'web\img\terreno2\player.png'
$motor = [System.Drawing.Image]::FromFile($motorPath)
$graphics.DrawImage($motor,60,24,136,208)
$memory = New-Object System.IO.MemoryStream
$iconPng.Save($memory,[System.Drawing.Imaging.ImageFormat]::Png)
$pngBytes = $memory.ToArray()
$writer = New-Object System.IO.BinaryWriter ([System.IO.File]::Create((Join-Path $buildDirectory 'juego.ico')))
$writer.Write([uint16]0); $writer.Write([uint16]1); $writer.Write([uint16]1)
$writer.Write([byte]0); $writer.Write([byte]0); $writer.Write([byte]0); $writer.Write([byte]0)
$writer.Write([uint16]1); $writer.Write([uint16]32); $writer.Write([uint32]$pngBytes.Length); $writer.Write([uint32]22); $writer.Write($pngBytes)
$writer.Dispose(); $memory.Dispose(); $motor.Dispose(); $graphics.Dispose(); $yellow.Dispose(); $iconPng.Dispose()
$archivePath = Join-Path $buildDirectory 'web.zip'
if (Test-Path -LiteralPath $archivePath) { Move-Item -LiteralPath $archivePath -Destination (Join-Path $buildDirectory ('web-anterior-' + (Get-Date -Format 'yyyyMMdd-HHmmss-ffff') + '.zip')) }
[System.IO.Compression.ZipFile]::CreateFromDirectory((Join-Path $taskRoot 'web'),$archivePath,[System.IO.Compression.CompressionLevel]::Optimal,$false)
Push-Location $taskRoot
try {
    dotnet publish .\native\AutecoRacersPortable.csproj -c Release -o .\dist --nologo
    if ($LASTEXITCODE -ne 0) { throw 'La compilación falló.' }
    Get-FileHash -Algorithm SHA256 -LiteralPath '.\dist\Auteco Racers Portable.exe'
} finally { Pop-Location }
