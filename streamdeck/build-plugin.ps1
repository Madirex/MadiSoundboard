$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.IO.Compression
Add-Type -AssemblyName System.IO.Compression.FileSystem
Add-Type -AssemblyName System.Drawing
$plugin = Join-Path $PSScriptRoot 'com.madirex.madisoundboard.sdPlugin'
$utf8 = New-Object System.Text.UTF8Encoding($false)

$dist = Join-Path (Split-Path $PSScriptRoot -Parent) 'dist'
New-Item -ItemType Directory -Force $dist | Out-Null
$package = Join-Path $dist 'com.madirex.madisoundboard.streamDeckPlugin'
$archive = "$package.zip"
Compress-Archive -LiteralPath $plugin -DestinationPath $archive -Force
Move-Item -LiteralPath $archive -Destination $package -Force
