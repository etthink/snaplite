$ErrorActionPreference = 'Stop'
Set-Location (Join-Path $PSScriptRoot '..')
$csc = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
if (!(Test-Path $csc)) { throw 'Framework compiler missing' }
New-Item -Force -ItemType Directory build-ci | Out-Null
$refs = @('/r:System.dll','/r:System.Core.dll','/r:System.Windows.Forms.dll','/r:System.Drawing.dll',('/r:'+(Join-Path (Split-Path $csc) 'System.Web.Extensions.dll')))
$opts = @('/nologo','/optimize+','/platform:anycpu')
$icon = @()
if (Test-Path src/app.ico) { $icon += '/win32icon:src/app.ico' }
& $csc @opts @refs @icon /target:winexe /out:build-ci/SnapLite.exe src/SnapLite.cs src/OcrLocal.cs
if ($LASTEXITCODE -ne 0 -or !(Test-Path build-ci/SnapLite.exe)) { throw 'Application compilation failed' }
& $csc @opts @refs /target:exe /out:build-ci/OcrLayoutTests.exe /main:SnapLite.CiTests src/OcrLocal.cs tests/OcrLayoutTests.cs
if ($LASTEXITCODE -ne 0) { throw 'Test compilation failed' }
& ./build-ci/OcrLayoutTests.exe
if ($LASTEXITCODE -ne 0) { throw 'OCR layout regression failed' }
