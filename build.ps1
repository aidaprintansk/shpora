$ErrorActionPreference = 'Stop'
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

$csc = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
if (!(Test-Path $csc)) { $csc = Join-Path $env:WINDIR 'Microsoft.NET\Framework\v4.0.30319\csc.exe' }
if (!(Test-Path $csc)) { throw 'Microsoft .NET Framework compiler not found' }
& $csc /nologo /target:winexe /platform:anycpu /optimize+ /codepage:65001 /win32icon:build\shpora.ico /out:dist\Shpora-Portable.exe /reference:System.Windows.Forms.dll /reference:System.Drawing.dll /reference:System.Xml.dll /reference:System.Web.Extensions.dll /reference:System.IO.Compression.dll "/resource:build\doom-engine.zip,Shpora.Doom.Engine.zip" "/resource:build\doom-data.zip,Shpora.Doom.Data.zip" "/resource:build\doom-source.zip,Shpora.Doom.Source.zip" "/resource:THIRD-PARTY-NOTICES.txt,Shpora.Doom.Notices.txt" src\Shpora.cs build\Version.cs
if ($LASTEXITCODE -ne 0) { throw 'Compilation failed' }
$test = Start-Process -FilePath (Join-Path $PWD 'dist\Shpora-Portable.exe') -ArgumentList '--self-test' -Wait -PassThru
if ($test.ExitCode -ne 0) { throw 'Persistence self-test failed' }
$iscc = Join-Path ${env:ProgramFiles(x86)} 'Inno Setup 6\ISCC.exe'
if (!(Test-Path $iscc)) { $iscc = (Get-Command ISCC.exe -ErrorAction Stop).Source }
& $iscc "/DAppVersion=$version" installer\Shpora.iss
if ($LASTEXITCODE -ne 0) { throw 'Installer build failed' }
if (!(Test-Path dist\Shpora-Setup.exe)) { throw 'Installer output missing' }

Get-ChildItem dist -Filter '*.exe' | ForEach-Object {
    "{0}  {1}" -f (Get-FileHash $_.FullName -Algorithm SHA256).Hash.ToLowerInvariant(),$_.Name
} | Set-Content dist\SHA256SUMS.txt -Encoding ASCII
