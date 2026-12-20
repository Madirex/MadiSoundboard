param([switch]$PortableOnly)

$ErrorActionPreference = 'Stop'
$compiler = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
$cache = Join-Path $PSScriptRoot '.build'
$dist = Join-Path $PSScriptRoot 'dist'
$output = Join-Path $dist 'MadiSoundboard'
$exe = Join-Path $output 'MadiSoundboard.exe'
$dll = Join-Path $output 'NAudio.dll'
New-Item -ItemType Directory -Force $cache, $output | Out-Null
Add-Type -AssemblyName System.IO.Compression.FileSystem

function Get-PinnedPackage([string]$Name, [string]$Url, [string]$Hash) {
    $path = Join-Path $cache $Name
    if (-not (Test-Path -LiteralPath $path)) {
        $download = "$path.download"
        Invoke-WebRequest -UseBasicParsing -Uri $Url -OutFile $download
        Move-Item -LiteralPath $download -Destination $path
    }
    if ((Get-FileHash -LiteralPath $path -Algorithm SHA256).Hash -ne $Hash) {
        throw "La suma SHA-256 de $Name no coincide."
    }
    return $path
}

$naudio = Get-PinnedPackage 'NAudio.1.10.0.nupkg' 'https://api.nuget.org/v3-flatcontainer/naudio/1.10.0/naudio.1.10.0.nupkg' 'E4A80EED41DAD794695F9C114432DE4667D20BDFA80825AA94D159708CF29217'
$archive = [IO.Compression.ZipFile]::OpenRead($naudio)
try {
    [IO.Compression.ZipFileExtensions]::ExtractToFile($archive.GetEntry('lib/net35/NAudio.dll'), $dll, $true)
} finally {
    $archive.Dispose()
}

$rnnoise = Get-PinnedPackage 'rnnoise-ucrt64.tar.zst' 'https://repo.msys2.org/mingw/ucrt64/mingw-w64-ucrt-x86_64-rnnoise-0.2-2-any.pkg.tar.zst' '6892ED69C436E9D5F006DF8B3FCF7EFB2F57D556338DB545EB8E2D6E55A820CF'
& tar.exe -xf $rnnoise -C $cache 'ucrt64/bin/librnnoise-0.dll' 'ucrt64/share/licenses/rnnoise/LICENSE'
if ($LASTEXITCODE -ne 0) {
    throw 'No se pudo extraer RNNoise.'
}
Copy-Item -LiteralPath (Join-Path $cache 'ucrt64\bin\librnnoise-0.dll') -Destination $output
Copy-Item -LiteralPath (Join-Path $cache 'ucrt64\share\licenses\rnnoise\LICENSE') -Destination (Join-Path $output 'LICENSE-RNNoise.txt')

$webp = Get-PinnedPackage 'libwebp-ucrt64.tar.zst' 'https://mirror.msys2.org/mingw/ucrt64/mingw-w64-ucrt-x86_64-libwebp-1.6.0-1-any.pkg.tar.zst' '34FF8396C403D484C8777AD49AD0FC06DFB94FADF6F14BCF84D50C45BC6FD17E'
$webpFiles = @('libwebp-7.dll', 'libwebpdemux-2.dll', 'libsharpyuv-0.dll')
$webpEntries = @($webpFiles | ForEach-Object { "ucrt64/bin/$_" }) + 'ucrt64/share/licenses/libwebp/COPYING'
& tar.exe -xf $webp -C $cache $webpEntries
if ($LASTEXITCODE -ne 0) {
    throw 'No se pudo extraer libwebp.'
}
foreach ($file in $webpFiles) {
    Copy-Item -LiteralPath (Join-Path $cache "ucrt64\bin\$file") -Destination $output
}
Copy-Item -LiteralPath (Join-Path $cache 'ucrt64\share\licenses\libwebp\COPYING') -Destination (Join-Path $output 'LICENSE-WebP.txt')

$icon = Join-Path $PSScriptRoot 'assets\MadiSoundboard.ico'
$sources = @(Get-ChildItem -LiteralPath (Join-Path $PSScriptRoot 'src') -Filter '*.cs' | ForEach-Object FullName)
& $compiler /nologo /target:winexe /platform:x64 /optimize+ /codepage:65001 "/win32icon:$icon" "/out:$exe" "/reference:$dll" /reference:System.Windows.Forms.dll /reference:System.Drawing.dll /reference:System.Runtime.Serialization.dll /reference:System.IO.Compression.dll /reference:System.IO.Compression.FileSystem.dll /reference:System.Web.Extensions.dll $sources
if ($LASTEXITCODE -ne 0) {
    throw 'Falló la compilación.'
}
foreach ($file in 'LICENSE', 'LICENSE-NAudio.txt', 'README.md') {
    Copy-Item -LiteralPath (Join-Path $PSScriptRoot $file) -Destination $output
}
Compress-Archive -LiteralPath $output -DestinationPath (Join-Path $dist 'MadiSoundboard-Portable-x64.zip') -Force

if (-not $PortableOnly) {
    $driver = Get-PinnedPackage 'VBCABLE_Driver_Pack46.zip' 'https://download.vb-audio.com/Download_CABLE/VBCABLE_Driver_Pack46.zip' 'BC44E8974191A5A2427D6C979E2DAB08DBB09925F3F435DFA2F0BA3E45B6EB90'
    $innoPackage = Get-PinnedPackage 'Tools.InnoSetup.7.1.0.nupkg' 'https://api.nuget.org/v3-flatcontainer/tools.innosetup/7.1.0/tools.innosetup.7.1.0.nupkg' 'AAD15C662593C6F5656457A5C001F4591BABD72820CACF63F9706D4AF5D93B75'
    $innoRoot = Join-Path $cache 'InnoSetup-7.1.0'
    $inno = Join-Path $innoRoot 'tools\ISCC.exe'
    if (-not (Test-Path -LiteralPath $inno)) {
        $archive = [IO.Compression.ZipFile]::OpenRead($innoPackage)
        try {
            foreach ($entry in $archive.Entries) {
                if ($entry.FullName.StartsWith('tools/') -and $entry.Name) {
                    $file = Join-Path $innoRoot $entry.FullName
                    New-Item -ItemType Directory -Force (Split-Path -Parent $file) | Out-Null
                    [IO.Compression.ZipFileExtensions]::ExtractToFile($entry, $file, $true)
                }
            }
        } finally {
            $archive.Dispose()
        }
    }
    & $inno "/DPayloadDir=$output" "/DDriverArchive=$driver" "/DDistDir=$dist" (Join-Path $PSScriptRoot 'installer.iss')
    if ($LASTEXITCODE -ne 0) {
        throw 'Falló la compilación del instalador.'
    }
}
