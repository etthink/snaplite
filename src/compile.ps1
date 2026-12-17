# 轻截 SnapLite 编译脚本
# 用系统自带的 .NET Framework csc.exe 编译，无需 Visual Studio / .NET SDK。
# 用法：在 src 目录执行  powershell -NoProfile -ExecutionPolicy Bypass -File .\compile.ps1
# 产物：src 与项目根目录的 SnapLite.exe（成功编译后同步）

$ErrorActionPreference = 'Stop'
[Console]::OutputEncoding = [System.Text.Encoding]::UTF8

$d = $PSScriptRoot
$csc = "C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe"

if (-not (Test-Path $csc)) { "找不到 csc.exe：$csc"; exit 1 }

$stage = Join-Path ([System.IO.Path]::GetTempPath()) ("SnapLite-build-" + [guid]::NewGuid().ToString("N"))
$build = Join-Path $stage "SnapLite.exe"
$srcExe = Join-Path $d "SnapLite.exe"
$rootExe = Join-Path (Split-Path $d -Parent) "SnapLite.exe"
if (Get-Process SnapLite -ErrorAction SilentlyContinue) {
  Write-Error "请先退出所有 SnapLite 进程，然后重新运行编译脚本。"
  exit 1
}
New-Item -ItemType Directory -Path $stage | Out-Null

$list = @(
  "/nologo", "/target:winexe", "/optimize+", "/platform:anycpu", "/codepage:65001",
  "/out:$build",
  "/r:System.dll", "/r:System.Core.dll", "/r:System.Windows.Forms.dll", "/r:System.Drawing.dll",
  "/r:C:\Windows\Microsoft.NET\Framework64\v4.0.30319\System.Web.Extensions.dll"
)
if (Test-Path "$d\app.ico") { $list += "/win32icon:$d\app.ico" }

$list += "$d\SnapLite.cs"
$list += "$d\OcrLocal.cs"

try {
  & $csc $list
  $code = $LASTEXITCODE
  "退出码: $code"
  if ($code -ne 0 -or -not (Test-Path $build)) { exit 1 }
  # 编译期间若启动了 SnapLite，拒绝覆盖正在运行的版本。
  if (Get-Process SnapLite -ErrorAction SilentlyContinue) {
    Write-Error '请先退出所有 SnapLite 进程，然后重新运行编译脚本。'
    exit 1
  }
  Copy-Item $build $srcExe -Force
  Copy-Item $build $rootExe -Force
  $f = Get-Item $rootExe
  "已同步 src 与项目根目录 exe: " + $f.FullName
  "exe 大小: " + [math]::Round($f.Length / 1KB, 1) + " KB  " + $f.LastWriteTime
  exit 0
}
finally {
  Remove-Item $stage -Recurse -Force -ErrorAction SilentlyContinue
}
