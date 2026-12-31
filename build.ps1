$ErrorActionPreference = 'Stop'
$ProgressPreference = 'SilentlyContinue'
Set-Location $PSScriptRoot
$version = (Get-Content VERSION -Raw).Trim()
if ($version -notmatch '^\d+\.\d+\.\d+$') { throw 'Invalid version' }
New-Item -ItemType Directory -Force -Path build, dist | Out-Null
Add-Type -AssemblyName System.Drawing
$bmp = New-Object System.Drawing.Bitmap 64,64
$g = [System.Drawing.Graphics]::FromImage($bmp)
$g.Clear([System.Drawing.Color]::Transparent)
$g.SmoothingMode = [System.Drawing.Drawing2D.SmoothingMode]::AntiAlias
$paper = New-Object System.Drawing.SolidBrush ([System.Drawing.Color]::FromArgb(242,211,137))
$ink = New-Object System.Drawing.Pen ([System.Drawing.Color]::FromArgb(42,44,47)), 4
$fold = New-Object System.Drawing.SolidBrush ([System.Drawing.Color]::FromArgb(205,170,102))
$g.FillRectangle($paper,8,7,48,50)
$g.FillPolygon($fold, [System.Drawing.Point[]]@([System.Drawing.Point]::new(40,57),[System.Drawing.Point]::new(56,41),[System.Drawing.Point]::new(40,41)))
$g.DrawLine($ink,18,21,46,21)
$g.DrawLine($ink,18,30,46,30)
$g.DrawLine($ink,18,39,34,39)
$icon = [System.Drawing.Icon]::FromHandle($bmp.GetHicon())
$stream = [System.IO.File]::Create((Join-Path $PWD 'build\shpora.ico'))
try { $icon.Save($stream) } finally { $stream.Dispose(); $icon.Dispose(); $g.Dispose(); $ink.Dispose(); $paper.Dispose(); $fold.Dispose(); $bmp.Dispose() }

@"
using System.Reflection;
[assembly: AssemblyTitle("Shpora")]
[assembly: AssemblyProduct("Shpora")]
[assembly: AssemblyDescription("Minimal floating notes for Windows")]
[assembly: AssemblyCompany("aidaprintansk")]
[assembly: AssemblyVersion("$version.0")]
[assembly: AssemblyFileVersion("$version.0")]
"@ | Set-Content build\Version.cs -Encoding UTF8


[Net.ServicePointManager]::SecurityProtocol = [Net.SecurityProtocolType]::Tls12
function Get-PinnedBundle([string]$Url,[string]$Path,[string]$Sha256) {
    if (!(Test-Path $Path) -or ((Get-FileHash $Path -Algorithm SHA256).Hash -ne $Sha256)) {
        Invoke-WebRequest -UseBasicParsing -Uri $Url -OutFile $Path
    }
    if ((Get-FileHash $Path -Algorithm SHA256).Hash -ne $Sha256) {
        throw "Unexpected SHA256 for $Path"
    }
}
Get-PinnedBundle 'https://github.com/chocolate-doom/chocolate-doom/releases/download/chocolate-doom-3.1.1/chocolate-doom-3.1.1-win64.zip' 'build\doom-engine.zip' '58c34c61ae954493fce5ff01fd553898240a0de25658aa97b43ac9510c49581f'
Get-PinnedBundle 'https://github.com/freedoom/freedoom/releases/download/v0.13.0/freedoom-0.13.0.zip' 'build\doom-data.zip' '3f9b264f3e3ce503b4fb7f6bdcb1f419d93c7b546f4df3e874dd878db9688f59'
Invoke-WebRequest -UseBasicParsing -Uri 'https://github.com/chocolate-doom/chocolate-doom/archive/refs/tags/chocolate-doom-3.1.1.zip' -OutFile 'build\doom-source.zip'


Get-PinnedBundle 'https://github.com/micjahn/ZXing.Net/releases/download/v0.16.11.0/ZXing.Net.0.16.11.0.zip' 'build\zxing.zip' '260890da6c39815f41ea9d8ed5053dfb2bf37d0ba5f4cb9f6a013c0ae0056606'
Add-Type -AssemblyName System.IO.Compression.FileSystem
$archive = [System.IO.Compression.ZipFile]::OpenRead((Join-Path $PWD 'build\zxing.zip'))
try {
    $entry = @($archive.Entries | Where-Object { $_.FullName -match '(?i)(^|[/\\])net4\.0[/\\]zxing\.dll$' })
    if ($entry.Count -ne 1) { throw 'ZXing .NET Framework 4.0 assembly not found in release archive' }
    [System.IO.Compression.ZipFileExtensions]::ExtractToFile($entry[0],(Join-Path $PWD 'build\zxing.dll'),$true)
} finally { $archive.Dispose() }
Invoke-WebRequest -UseBasicParsing -Uri 'https://raw.githubusercontent.com/micjahn/ZXing.Net/v0.16.11.0/COPYING' -OutFile 'build\zxing-license.txt'


Get-PinnedBundle 'https://github.com/ImageMagick/ImageMagick/releases/download/7.1.2-38/ImageMagick-7.1.2-38-portable-Q16-x64.7z' 'build\magick.7z' '19fa9c5a02bbcb3f980f47b27d2fc3170dc94839dcd412661526676fd92b37a7'
Get-PinnedBundle 'https://github.com/libjpeg-turbo/libjpeg-turbo/releases/download/3.2.2/libjpeg-turbo-3.2.2-vc-x64.exe' 'build\jpeg-turbo.exe' '840e57bcadd672694fdd7e5c1dee92b46a388a5c07d86cdd7189353ed1f4d702'
$seven = (Get-Command 7z.exe -ErrorAction SilentlyContinue).Source
if (!$seven) { $seven = Join-Path $env:ProgramFiles '7-Zip\7z.exe' }
$bundle = Join-Path $PWD ('build\images-'+[guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path $bundle | Out-Null
& $seven x -y "-o$bundle\magick" build\magick.7z | Out-Host
if ($LASTEXITCODE -ne 0) { throw 'ImageMagick extraction failed' }
& $seven x -y "-o$bundle\jpeg" build\jpeg-turbo.exe | Out-Host
if ($LASTEXITCODE -ne 0) { throw 'jpegtran extraction failed' }
if (@(Get-ChildItem $bundle -Recurse -Filter magick.exe).Count -ne 1 -or @(Get-ChildItem $bundle -Recurse -Filter jpegtran.exe).Count -ne 1) { throw 'Image toolkit executable missing' }
Copy-Item THIRD-PARTY-NOTICES.txt (Join-Path $bundle 'THIRD-PARTY-NOTICES.txt')
$zipPath = Join-Path $PWD 'build\images.zip'
if (Test-Path $zipPath) { Remove-Item -LiteralPath $zipPath }
[System.IO.Compression.ZipFile]::CreateFromDirectory($bundle,$zipPath,[System.IO.Compression.CompressionLevel]::Optimal,$false)

$csc = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
if (!(Test-Path $csc)) { $csc = Join-Path $env:WINDIR 'Microsoft.NET\Framework\v4.0.30319\csc.exe' }
if (!(Test-Path $csc)) { throw 'Microsoft .NET Framework compiler not found' }
$previewDefines = @()
if ($env:GITHUB_REF -eq 'refs/heads/tools/palettes-20261231') { $previewDefines = @('/define:SHPORA_PALETTES_PREVIEW') }
elseif ($env:GITHUB_REF -eq 'refs/heads/tools/clipboard-20261231') { $previewDefines = @('/define:SHPORA_CLIPBOARD_PREVIEW') }
& $csc @previewDefines /nologo /target:winexe /platform:anycpu /optimize+ /codepage:65001 /win32icon:build\shpora.ico /out:dist\Shpora-Portable.exe /reference:System.Windows.Forms.dll /reference:System.Drawing.dll /reference:System.Xml.dll /reference:System.Web.Extensions.dll /reference:System.IO.Compression.dll "/resource:build\doom-engine.zip,Shpora.Doom.Engine.zip" "/resource:build\doom-data.zip,Shpora.Doom.Data.zip" "/resource:build\doom-source.zip,Shpora.Doom.Source.zip" "/resource:THIRD-PARTY-NOTICES.txt,Shpora.Doom.Notices.txt" /reference:build\zxing.dll "/resource:build\zxing.dll,Shpora.Qr.ZXing.dll" "/resource:build\zxing-license.txt,Shpora.Qr.License" "/resource:build\images.zip,Shpora.Images.zip" src\Shpora.cs src\QrPane.cs src\ImageOptimizerPane.cs src\PressPane.cs src\Diagnostics.cs src\ModernSheetMenu.cs src\ShporaDesign.cs src\PalettePane.cs src\ShporaColorDialog.cs src\ClipboardPane.cs build\Version.cs
if ($LASTEXITCODE -ne 0) { throw 'Compilation failed' }
$test = Start-Process -FilePath (Join-Path $PWD 'dist\Shpora-Portable.exe') -ArgumentList '--self-test' -Wait -PassThru
if ($test.ExitCode -ne 0) { if (Test-Path dist\qr-test.log) { Get-Content dist\qr-test.log }; if (Test-Path dist\image-test.log) { Get-Content dist\image-test.log }; throw "Self-test failed: $($test.ExitCode)" }
$uiTest = Start-Process -FilePath (Join-Path $PWD 'dist\Shpora-Portable.exe') -ArgumentList '--ui-test' -PassThru
if (!$uiTest.WaitForExit(90000)) { $uiTest.Kill(); throw 'UI regression test timed out' }
$uiTest.Refresh()
Get-ChildItem build\ui-test -Recurse -Filter shpora.log* -ErrorAction SilentlyContinue | ForEach-Object {
    Get-Content -LiteralPath $_.FullName -TotalCount 150 | ForEach-Object { if ($_.Length -lt 2000) { Write-Host $_ } }
}
if ($uiTest.ExitCode -ne 0) { throw "UI regression test failed: $($uiTest.ExitCode)" }
Get-Content build\ui-test\result.txt
$iscc = Join-Path ${env:ProgramFiles(x86)} 'Inno Setup 6\ISCC.exe'
if (!(Test-Path $iscc)) { $iscc = (Get-Command ISCC.exe -ErrorAction Stop).Source }
& $iscc "/DAppVersion=$version" installer\Shpora.iss
if ($LASTEXITCODE -ne 0) { throw 'Installer build failed' }
if (!(Test-Path dist\Shpora-Setup.exe)) { throw 'Installer output missing' }

Get-ChildItem dist -Filter '*.exe' | ForEach-Object {
    "{0}  {1}" -f (Get-FileHash $_.FullName -Algorithm SHA256).Hash.ToLowerInvariant(),$_.Name
} | Set-Content dist\SHA256SUMS.txt -Encoding ASCII
