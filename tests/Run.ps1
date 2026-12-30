param([Parameter(Mandatory)][string]$Core, [Parameter(Mandatory)][string]$Certificate, [Parameter(Mandatory)][string]$Scratch, [Parameter(Mandatory)][string]$WebViewSdk)
$ErrorActionPreference = 'Stop'
$Core = (Resolve-Path -LiteralPath $Core).Path
$Certificate = (Resolve-Path -LiteralPath $Certificate).Path
$Scratch = (Resolve-Path -LiteralPath $Scratch).Path
$compiler = Join-Path $env:windir 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
$engine = Join-Path $Scratch 'LumenVPNTests.exe'
$files = (Get-ChildItem -LiteralPath (Split-Path $PSScriptRoot) -Filter '*.cs').FullName
$libraries = '/r:System.Net.Http.dll','/r:System.Security.dll','/r:System.Web.Extensions.dll','/r:System.IO.Compression.dll','/r:System.Management.dll'
$libraries += 'Microsoft.Web.WebView2.Core.dll','Microsoft.Web.WebView2.WinForms.dll' | ForEach-Object { '/r:' + (Join-Path (Resolve-Path $WebViewSdk).Path "lib\net462\$_") }
& $compiler /nologo /target:exe /platform:x64 /main:LumenVPN.Tests /codepage:65001 "/out:$engine" @libraries @files "$PSScriptRoot\Tests.cs"
if ($LASTEXITCODE -ne 0) { throw 'Test compilation failed.' }
& $engine $Core $Certificate
if ($LASTEXITCODE -ne 0) { throw 'Test execution failed.' }
