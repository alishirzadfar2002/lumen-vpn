param([Parameter(Mandatory)][string]$MakeNsis, [Parameter(Mandatory)][string]$WebViewPackage, [Parameter(Mandatory)][string]$CoreArchive, [Parameter(Mandatory)][string]$XrayArchive, [string]$Destination = (Join-Path $PSScriptRoot '..'))
$ErrorActionPreference = 'Stop'
$Destination = (Resolve-Path -LiteralPath $Destination).Path
$MakeNsis = (Resolve-Path -LiteralPath $MakeNsis).Path
$WebViewPackage = (Resolve-Path -LiteralPath $WebViewPackage).Path
if ((Get-FileHash -LiteralPath $WebViewPackage).Hash -ne '90778DEB1B77E36292828B4B5833C9255C27533F40E0DDD55891AE718944EDC4') { throw 'Expected the official Microsoft.Web.WebView2 1.0.4314.35 NuGet archive.' }
$CoreArchive = (Resolve-Path -LiteralPath $CoreArchive).Path
$corePackage = 'sing-box-1.15.0-alpha.16-windows-amd64'
if ((Get-FileHash -LiteralPath $CoreArchive).Hash -ne '4956B86FAB1E436E6EB079A39B99C077BF4DB756275208295873FC734C4BFE68') { throw "Expected the official $corePackage archive." }
$XrayArchive = (Resolve-Path -LiteralPath $XrayArchive).Path
if ((Get-FileHash -LiteralPath $XrayArchive).Hash -ne '1262522266337B824F07BEB8E1375786B437683B3890105469088F8E17E0A69D') { throw 'Expected the official Xray 26.11.9 Windows x64 archive.' }
$compiler = Join-Path $env:windir 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
$stageName = '.lumenvpn-build-' + [Guid]::NewGuid().ToString('N')
$stage = Join-Path $Destination $stageName
New-Item -ItemType Directory -Force -Path $stage | Out-Null
$icon = Join-Path $stage 'lumenvpn.ico'
Add-Type -AssemblyName System.Drawing
$source = [Drawing.Bitmap]::FromFile((Join-Path $PSScriptRoot 'LumenVPN-Logo.png'))
$sizes = 16,24,32,48,64,128,256
$frames = [Collections.Generic.List[byte[]]]::new()
try {
    $crop = [Drawing.Rectangle]::new(105,105,1050,1050)
    foreach ($size in $sizes) {
        $bitmap = [Drawing.Bitmap]::new($size,$size,[Drawing.Imaging.PixelFormat]::Format32bppArgb)
        $graphic = [Drawing.Graphics]::FromImage($bitmap)
        $png = [IO.MemoryStream]::new()
        try {
            $graphic.InterpolationMode = 'HighQualityBicubic'
            $graphic.PixelOffsetMode = 'HighQuality'
            $graphic.DrawImage($source,[Drawing.Rectangle]::new(0,0,$size,$size),$crop,[Drawing.GraphicsUnit]::Pixel)
            $bitmap.Save($png,[Drawing.Imaging.ImageFormat]::Png)
            $frames.Add($png.ToArray())
        } finally { $png.Dispose(); $graphic.Dispose(); $bitmap.Dispose() }
    }
} finally { $source.Dispose() }
$writer = New-Object IO.BinaryWriter ([IO.File]::Create($icon))
try {
    $writer.Write([uint16]0); $writer.Write([uint16]1); $writer.Write([uint16]$sizes.Count)
    $offset = 6 + 16 * $sizes.Count
    for ($index=0; $index -lt $sizes.Count; $index++) {
        $dimension = [byte]($sizes[$index] % 256)
        $writer.Write($dimension); $writer.Write($dimension); $writer.Write([uint16]0)
        $writer.Write([uint16]1); $writer.Write([uint16]32); $writer.Write([uint32]$frames[$index].Length); $writer.Write([uint32]$offset)
        $offset += $frames[$index].Length
    }
    foreach ($frame in $frames) { $writer.Write($frame) }
} finally { $writer.Dispose() }
$program = Join-Path $stage 'LumenVPN.exe'
$engine = New-Item -ItemType Directory -Path (Join-Path $stage 'core')
Expand-Archive -LiteralPath $CoreArchive -DestinationPath (Join-Path $stage 'core-release')
Copy-Item -LiteralPath @("$stage\core-release\$corePackage\sing-box.exe", "$stage\core-release\$corePackage\libcronet.dll", "$stage\core-release\$corePackage\LICENSE") -Destination $engine.FullName
Copy-Item -LiteralPath @("$PSScriptRoot\Engine-Notices.txt", "$PSScriptRoot\GPL-3.0.txt") -Destination $engine.FullName
Expand-Archive -LiteralPath $XrayArchive -DestinationPath (Join-Path $stage 'xray-release')
Copy-Item -LiteralPath "$stage\xray-release\xray.exe" -Destination $engine.FullName
Copy-Item -LiteralPath "$stage\xray-release\LICENSE" -Destination (Join-Path $engine.FullName 'Xray-LICENSE.txt')
$sdk = Join-Path $stage 'sdk'
Expand-Archive -LiteralPath $WebViewPackage -DestinationPath $sdk -Force
$dependencies = 'Microsoft.Web.WebView2.Core.dll','Microsoft.Web.WebView2.WinForms.dll'
foreach ($library in $dependencies) { Copy-Item -LiteralPath (Join-Path "$sdk\lib\net462" $library) -Destination $stage }
Copy-Item -LiteralPath "$sdk\build\native\x64\WebView2Loader.dll" -Destination $stage
Copy-Item -LiteralPath "$sdk\LICENSE.txt" -Destination (Join-Path $stage 'WebView2-LICENSE.txt')
$web = New-Item -ItemType Directory -Path (Join-Path $stage 'web') -Force
Copy-Item -LiteralPath (Get-ChildItem "$PSScriptRoot\web" -File).FullName -Destination $web.FullName
Copy-Item -LiteralPath (Join-Path $PSScriptRoot 'LumenVPN-Logo.png') -Destination (Join-Path $web.FullName 'logo.png')
$files = (Get-ChildItem -LiteralPath $PSScriptRoot -Filter '*.cs').FullName
$libraries = '/r:System.Net.Http.dll','/r:System.Security.dll','/r:System.Web.Extensions.dll','/r:System.IO.Compression.dll','/r:System.Management.dll'
$libraries += $dependencies | ForEach-Object { '/r:' + (Join-Path $stage $_) }
& $compiler /nologo /utf8output /target:winexe /platform:x64 /optimize+ /codepage:65001 "/win32icon:$icon" "/win32manifest:$PSScriptRoot\LumenVPN.manifest" "/out:$program" @libraries @files
if ($LASTEXITCODE -ne 0) { throw 'Application compilation failed.' }
& $MakeNsis "/DAPPDIR=$stage" "/DAPPICON=$icon" "/DOUTPUT=$Destination\LumenVPN-0.6.0-Setup-x64.exe" "$PSScriptRoot\Setup.nsi"
if ($LASTEXITCODE -ne 0) { throw 'NSIS packaging failed.' }
Compress-Archive -LiteralPath @($program, "$stage\WebView2Loader.dll", "$stage\WebView2-LICENSE.txt", "$stage\Microsoft.Web.WebView2.Core.dll", "$stage\Microsoft.Web.WebView2.WinForms.dll", $web.FullName, $engine.FullName) -DestinationPath (Join-Path $Destination 'LumenVPN-0.6.0-Portable-x64.zip') -Force
$resolvedStage=(Resolve-Path -LiteralPath $stage).Path
if($resolvedStage -ne (Join-Path $Destination $stageName)) {throw 'Build scratch path mismatch.'}
Remove-Item -LiteralPath $resolvedStage -Recurse -Force
