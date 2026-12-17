# SnapLite：首次构建需要 .NET SDK 与 NuGet 网络，运行时离线。
param([switch]$SmokeTest)
$ErrorActionPreference = 'Stop'
[Console]::OutputEncoding = [System.Text.Encoding]::UTF8
$d = $PSScriptRoot
$root = Split-Path $d -Parent
$dest = Join-Path $root 'dist\SnapLite'
if (-not (Get-Command dotnet -ErrorAction SilentlyContinue)) { throw '请安装 .NET 10 SDK 后重试。' }
if (Get-Process SnapLite -ErrorAction SilentlyContinue) { throw '请先退出 SnapLite，再编译。' }
$stage = Join-Path ([System.IO.Path]::GetTempPath()) ("SnapLite-" + [guid]::NewGuid().ToString("N"))
try {
  dotnet build (Join-Path $d 'SnapLite.csproj') -c Release -o $stage
  if ($LASTEXITCODE -ne 0) { throw '编译失败' }
  if (-not (Test-Path (Join-Path $stage 'SnapLite.exe'))) { throw '未生成 EXE' }
  Copy-Item (Join-Path $root 'LICENSE') $stage
  Copy-Item (Join-Path $root 'THIRD-PARTY-NOTICES.md') $stage
  Copy-Item (Join-Path $root 'LICENSE-SimdPaddleOCR.txt') $stage
  if ($SmokeTest) {
    $report = Join-Path $stage 'ocr-smoke.txt'
    $p = Start-Process -FilePath (Join-Path $stage 'SnapLite.exe') -ArgumentList @('--ocr-smoke-test', ('"' + $report + '"')) -PassThru
    if (-not $p.WaitForExit(180000)) { $p.Kill(); throw 'OCR 自检超时' }
    if (Test-Path $report) { Get-Content $report -Encoding UTF8 }
    if ($p.ExitCode -ne 0 -or -not (Test-Path $report)) { throw 'OCR 自检失败' }
    $uiReport = Join-Path $stage 'ui-smoke.txt'
    $p = Start-Process -FilePath (Join-Path $stage 'SnapLite.exe') -ArgumentList @('--ui-smoke-test', ('"' + $uiReport + '"')) -PassThru
    if (-not $p.WaitForExit(45000)) { $p.Kill(); throw 'UI 自检超时' }
    if (Test-Path $uiReport) { Get-Content $uiReport -Encoding UTF8 }
    if ($p.ExitCode -ne 0 -or -not (Test-Path $uiReport)) { throw 'UI 自检失败' }
  }
  if (Get-Process SnapLite -ErrorAction SilentlyContinue) { throw '请先退出 SnapLite，再发布。' }
  if (Test-Path $dest) { Remove-Item $dest -Recurse -Force }
  New-Item -ItemType Directory -Path $dest -Force | Out-Null
  Copy-Item (Join-Path $stage '*') $dest -Recurse -Force
  $size = (Get-ChildItem $dest -File -Recurse | Measure-Object Length -Sum).Sum
  Write-Host ("发布目录: " + $dest + " / " + [math]::Round($size / 1MB, 2) + " MiB")
}
finally {
  if (Test-Path $stage) { Remove-Item $stage -Recurse -Force -ErrorAction SilentlyContinue }
}
