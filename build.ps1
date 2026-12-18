$ErrorActionPreference = 'Stop'
Set-Location -LiteralPath $PSScriptRoot
$fx = Join-Path $env:windir 'Microsoft.NET\Framework64\v4.0.30319'
$csc = Join-Path $fx 'csc.exe'
$common = @('/nologo','/codepage:65001','/optimize+','/platform:x64',"/lib:$fx\WPF",'/r:WindowsBase.dll',
    '/r:PresentationCore.dll','/r:PresentationFramework.dll','/r:System.Xaml.dll','/r:System.Windows.Forms.dll',
    '/r:System.Web.Extensions.dll','/resource:src\Main.xaml,YingCi.Main.xaml','src\*.cs')
New-Item -ItemType Directory -Path build -Force | Out-Null
& $csc /target:exe /out:Preview.exe /main:YingCi.Preview @common tests\Preview.cs
if ($LASTEXITCODE) { throw 'Preview compilation failed' }
& .\Preview.exe
if ($LASTEXITCODE) { throw 'Preview rendering failed' }
$name = [string]::Concat([char]0x4e2d,[char]0x6587,[char]0x5b57,[char]0x5e55,[char]0x52a9,[char]0x624b,'.exe')
& $csc /target:winexe "/out:$name" /win32icon:build\app.ico @common
if ($LASTEXITCODE) { throw 'App compilation failed' }
& $csc /target:exe /out:Verify.exe /main:YingCi.Verify @common tests\Verify.cs
if ($LASTEXITCODE) { throw 'Test compilation failed' }
& .\Verify.exe
if ($LASTEXITCODE) { throw 'SRT checks failed' }
