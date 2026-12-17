$ErrorActionPreference = 'Stop'
$root = (Resolve-Path (Join-Path $PSScriptRoot '..')).Path
Set-Location $root
$csc = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
if (!(Test-Path $csc)) { throw 'Framework compiler missing' }
New-Item -Force -ItemType Directory build-ci | Out-Null
$refs = @('/r:System.dll','/r:System.Core.dll','/r:System.Windows.Forms.dll','/r:System.Drawing.dll',('/r:'+(Join-Path (Split-Path $csc) 'System.Web.Extensions.dll')))
$opts = @('/nologo','/optimize+','/platform:anycpu')
$icon = @()
if (Test-Path src/app.ico) { $icon += ('/win32icon:'+(Join-Path $root 'src\app.ico')) }
$mainSource = Join-Path $root 'src\SnapLite.cs'
$ocrSource = Join-Path $root 'src\OcrLocal.cs'
$testSource = Join-Path $root 'tests\OcrLayoutTests.cs'
$appOut = Join-Path $root 'build-ci\SnapLite.exe'
$testOut = Join-Path $root 'build-ci\OcrLayoutTests.exe'
& $csc @opts @refs @icon /target:winexe ("/out:"+$appOut) $mainSource $ocrSource
if ($LASTEXITCODE -ne 0 -or !(Test-Path build-ci/SnapLite.exe)) { throw 'Application compilation failed' }
& $csc @opts @refs /target:exe ("/out:"+$testOut) /main:SnapLite.CiTests $ocrSource $testSource
if ($LASTEXITCODE -ne 0) { throw 'Test compilation failed' }
& ./build-ci/OcrLayoutTests.exe
if ($LASTEXITCODE -ne 0) { throw 'OCR layout regression failed' }
