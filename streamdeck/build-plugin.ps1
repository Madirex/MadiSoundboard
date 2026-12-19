$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.IO.Compression
Add-Type -AssemblyName System.IO.Compression.FileSystem
Add-Type -AssemblyName System.Drawing
$plugin = Join-Path $PSScriptRoot 'com.madirex.madisoundboard.sdPlugin'
$utf8 = New-Object System.Text.UTF8Encoding($false)

function Build-FolderIcon([int]$size, [string]$name) {
    $image = New-Object System.Drawing.Bitmap($size, $size)
    $graphics = [Drawing.Graphics]::FromImage($image)
    try {
        $graphics.SmoothingMode = [Drawing.Drawing2D.SmoothingMode]::AntiAlias
        $graphics.Clear([Drawing.Color]::FromArgb(45, 37, 71))
        $tab = New-Object Drawing.SolidBrush([Drawing.Color]::FromArgb(211, 176, 255))
        $body = New-Object Drawing.SolidBrush([Drawing.Color]::FromArgb(158, 113, 237))
        try {
            $graphics.FillRectangle($tab, [Drawing.RectangleF]::new($size * .15, $size * .29, $size * .37, $size * .17))
            $graphics.FillRectangle($body, [Drawing.RectangleF]::new($size * .15, $size * .39, $size * .70, $size * .40))
        } finally { $tab.Dispose(); $body.Dispose() }
        $image.Save((Join-Path $plugin ('images/' + $name)), [Drawing.Imaging.ImageFormat]::Png)
    } finally { $graphics.Dispose(); $image.Dispose() }
}

Build-FolderIcon 20 'folder.png'
Build-FolderIcon 40 'folder@2x.png'
Build-FolderIcon 72 'folder-key.png'
Build-FolderIcon 144 'folder-key@2x.png'

function Add-JsonEntry($archive, [string]$name, $value) {
    $entry = $archive.CreateEntry($name)
    $writer = New-Object System.IO.StreamWriter($entry.Open(), $utf8)
    try { $writer.Write(($value | ConvertTo-Json -Depth 20 -Compress)) }
    finally { $writer.Dispose() }
}

function Build-Profile([string]$name, [string]$model, [int]$rows, [int]$columns) {
    $path = Join-Path $plugin ($name + '.streamDeckProfile')
    $folder = ([guid]::NewGuid().ToString().ToUpperInvariant() + '.sdProfile')
    $page = [guid]::NewGuid().ToString().ToUpperInvariant()
    $actions = @{}
    for ($slot = 0; $slot -lt $rows * $columns; $slot++) {
        $row = [int][Math]::Floor($slot / $columns)
        $column = $slot % $columns
        $actions["$row,$column"] = @{
            ActionID = [guid]::NewGuid().ToString()
            LinkedTitle = $true
            Name = 'Carpeta de sonidos'
            Plugin = @{ Name = 'Madi Soundboard'; UUID = 'com.madirex.madisoundboard'; Version = '1.4.0.0' }
            Resources = $null
            Settings = @{ slot = $slot }
            State = 0
            States = @(@{ Title = '' })
            UUID = 'com.madirex.madisoundboard.folder-slot'
        }
    }
    $file = [IO.File]::Create($path)
    try {
        $archive = New-Object IO.Compression.ZipArchive($file, [IO.Compression.ZipArchiveMode]::Create)
        try {
            Add-JsonEntry $archive 'package.json' @{ AppVersion = '7.1.0'; DeviceModel = $model; FormatVersion = 1;
                OSType = 'Windows'; OSVersion = '10.0'; RequiredPlugins = @('com.madirex.madisoundboard') }
            Add-JsonEntry $archive "Profiles/$folder/manifest.json" @{
                Device = @{ Model = $model; UUID = [guid]::NewGuid().ToString() }
                Name = $name
                Pages = @{ Current = $page; Default = $page; Pages = @($page) }
                Version = '3.0'
            }
            Add-JsonEntry $archive "Profiles/$folder/Profiles/$page/manifest.json" @{
                Controllers = @(@{ Actions = $actions; Type = 'Keypad' })
                Icon = ''; Name = ''
            }
        } finally { $archive.Dispose() }
    } finally { $file.Dispose() }
}

Build-Profile 'Madi Sounds Galleon' 'GRETSCH' 3 4
Build-Profile 'Madi Sounds Standard' '20GBA9901' 3 5
$dist = Join-Path (Split-Path $PSScriptRoot -Parent) 'dist'
New-Item -ItemType Directory -Force $dist | Out-Null
Compress-Archive -LiteralPath $plugin -DestinationPath (Join-Path $dist 'com.madirex.madisoundboard.streamDeckPlugin') -Force
