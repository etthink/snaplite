# 生成内嵌离线 OCR 运行时的单文件发行版：dist\SnapLite.exe
# 用法：powershell -NoProfile -ExecutionPolicy Bypass -File .\package.ps1
$ErrorActionPreference = 'Stop'
[Console]::OutputEncoding = [System.Text.Encoding]::UTF8

$src = $PSScriptRoot
$root = Split-Path -Parent $src
$ocr = Join-Path $root 'ocr'
$dist = Join-Path $root 'dist'
$zip = Join-Path $dist 'SnapLite.OcrRuntime.zip'
$out = Join-Path $dist 'SnapLite.exe'

if (-not (Test-Path "$ocr\server.py") -or -not (Test-Path "$ocr\python\pythonw.exe")) {
    throw "缺少 ocr\server.py 或 ocr\python\pythonw.exe，无法打包"
}
New-Item -ItemType Directory -Path $dist -Force | Out-Null

# 源码版：先编译，再把新的小体积程序放到项目根目录。
& powershell.exe -NoProfile -ExecutionPolicy Bypass -File "$src\compile.ps1"
if ($LASTEXITCODE -ne 0) { throw "源码版编译失败：$LASTEXITCODE" }
Copy-Item "$src\SnapLite.exe" "$root\SnapLite.exe" -Force

Write-Output '正在压缩离线 OCR 运行时…'
if (Test-Path $zip) { Remove-Item -LiteralPath $zip -Force }
Add-Type -AssemblyName System.IO.Compression
Add-Type -AssemblyName System.IO.Compression.FileSystem
$archive = [System.IO.Compression.ZipFile]::Open($zip, [System.IO.Compression.ZipArchiveMode]::Create)
try {
    $files = Get-ChildItem -LiteralPath $ocr -Recurse -Force -File | Where-Object {
        $_.Extension -ne '.pyc' -and $_.Name -ne '.ready' -and $_.FullName -notmatch '\\__pycache__\\'
    }
    $buffer = New-Object byte[] (1024 * 1024)
    foreach ($f in $files) {
        $rel = $f.FullName.Substring($ocr.Length + 1).Replace('\', '/')
        $entry = $archive.CreateEntry($rel, [System.IO.Compression.CompressionLevel]::Optimal)
        $input = [System.IO.File]::OpenRead($f.FullName)
        try {
            $output = $entry.Open()
            try {
                while (($n = $input.Read($buffer, 0, $buffer.Length)) -gt 0) {
                    $output.Write($buffer, 0, $n)
                }
            } finally { $output.Dispose() }
        } finally { $input.Dispose() }
    }
} finally { $archive.Dispose() }
Write-Output ('压缩包：{0:N2} MB' -f ((Get-Item $zip).Length / 1MB))

$csc = 'C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe'
$gac = 'C:\Windows\Microsoft.NET\assembly\GAC_MSIL\System.Runtime.WindowsRuntime\v4.0_4.0.0.0__b77a5c561934e089\System.Runtime.WindowsRuntime.dll'
$md = 'C:\Windows\System32\WinMetadata'
if (-not (Test-Path $csc)) { throw "找不到 csc.exe：$csc" }
$list = @(
    '/nologo', '/target:winexe', '/optimize+', '/platform:anycpu',
    "/out:$out",
    '/r:System.dll', '/r:System.Core.dll', '/r:System.Windows.Forms.dll', '/r:System.Drawing.dll',
    '/r:System.IO.Compression.dll', '/r:System.IO.Compression.FileSystem.dll',
    '/r:C:\Windows\Microsoft.NET\Framework64\v4.0.30319\System.Web.Extensions.dll',
    "/r:$gac"
)
foreach ($f in @('Windows.Foundation.winmd','Windows.Foundation.Collections.winmd','Windows.Media.winmd','Windows.Globalization.winmd','Windows.Graphics.winmd','Windows.Storage.winmd','Windows.Storage.Streams.winmd','Windows.UI.winmd')) {
    if (Test-Path "$md\$f") { $list += "/r:$md\$f" }
}
foreach ($f in @('System.Runtime','System.Runtime.Extensions','System.ObjectModel','System.Threading.Tasks','System.Runtime.InteropServices.WindowsRuntime')) {
    $g = Get-ChildItem "C:\Windows\Microsoft.NET\assembly\GAC_MSIL\$f" -Recurse -Filter "$f.dll" -ErrorAction SilentlyContinue | Select-Object -First 1
    if ($g) { $list += '/r:' + $g.FullName }
}
$list += "/win32icon:$src\app.ico"
$list += "/resource:$zip,SnapLite.OcrRuntime"
$list += "$src\SnapLite.cs"
$list += "$src\Ocr.cs"
$list += "$src\OcrLocal.cs"

if (Test-Path $out) { Remove-Item -LiteralPath $out -Force }
& $csc @list
if ($LASTEXITCODE -ne 0) { throw "单文件版编译失败：$LASTEXITCODE" }
Remove-Item -LiteralPath $zip -Force
$exe = Get-Item $out
Write-Output ('单文件版：{0}（{1:N2} MB）' -f $exe.FullName, ($exe.Length / 1MB))
Write-Output ('SHA256：{0}' -f (Get-FileHash $out -Algorithm SHA256).Hash)
