# 轻截 SnapLite 编译脚本
# 用系统自带的 .NET Framework csc.exe 编译，无需 Visual Studio / .NET SDK。
# 用法：在 src 目录执行  powershell -NoProfile -ExecutionPolicy Bypass -File .\compile.ps1
# 产物：与本脚本同目录的 SnapLite.exe

$ErrorActionPreference = 'Continue'
[Console]::OutputEncoding = [System.Text.Encoding]::UTF8

$d = $PSScriptRoot
$csc = "C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
$gac = "C:\Windows\Microsoft.NET\assembly\GAC_MSIL\System.Runtime.WindowsRuntime\v4.0_4.0.0.0__b77a5c561934e089\System.Runtime.WindowsRuntime.dll"
$md = "C:\Windows\System32\WinMetadata"

if (-not (Test-Path $csc)) { "找不到 csc.exe：$csc"; exit 1 }

$list = @(
  "/nologo", "/target:winexe", "/optimize+", "/platform:anycpu",
  "/out:$d\SnapLite.exe",
  "/r:System.dll", "/r:System.Core.dll", "/r:System.Windows.Forms.dll", "/r:System.Drawing.dll",
  "/r:System.IO.Compression.dll", "/r:System.IO.Compression.FileSystem.dll",
  "/r:C:\Windows\Microsoft.NET\Framework64\v4.0.30319\System.Web.Extensions.dll",
  "/r:$gac"
)
# WinRT 元数据（系统 OCR 兜底用），缺哪个跳过哪个
foreach ($f in @("Windows.Foundation.winmd","Windows.Foundation.Collections.winmd","Windows.Media.winmd","Windows.Globalization.winmd","Windows.Graphics.winmd","Windows.Storage.winmd","Windows.Storage.Streams.winmd","Windows.UI.winmd")) {
  if (Test-Path "$md\$f") { $list += "/r:$md\$f" }
}
# GAC 门面程序集
foreach ($f in @("System.Runtime","System.Runtime.Extensions","System.ObjectModel","System.Threading.Tasks","System.Runtime.InteropServices.WindowsRuntime")) {
  $g = Get-ChildItem "C:\Windows\Microsoft.NET\assembly\GAC_MSIL\$f" -Recurse -Filter "$f.dll" -ErrorAction SilentlyContinue | Select-Object -First 1
  if ($g) { $list += "/r:" + $g.FullName }
}
if (Test-Path "$d\app.ico") { $list += "/win32icon:$d\app.ico" }

$list += "$d\SnapLite.cs"
$list += "$d\Ocr.cs"
$list += "$d\OcrLocal.cs"

& $csc $list
"退出码: $LASTEXITCODE"
if (Test-Path "$d\SnapLite.exe") {
  $f = Get-Item "$d\SnapLite.exe"
  "exe 大小: " + [math]::Round($f.Length / 1KB, 1) + " KB  " + $f.LastWriteTime
  "提示: 覆盖安装目录前请先结束 SnapLite 进程，覆盖后重新启动才生效。"
}
