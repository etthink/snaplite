# 轻截 SnapLite

极简 Windows 截图工具。运行后只驻留托盘，无主窗口。C# / WinForms / .NET Framework 4.8，纯 C# 离线 PP-OCRv6 Small。

## 操作

- F7 截图（托盘左键也可触发），F8 从剪贴板贴图；若被占用，托盘菜单显示实际备用键。
- 冻结屏幕后点击窗口或拖动框选，选区留在原屏幕，支持拖动、八个调整点、放大镜与 RGB。
- 选区边缘浮动工具栏：选区、矩形、椭圆、箭头、画笔、荧光笔、马赛克、文字、颜色、撤销、取字、贴图、保存、取消、复制。文字直接在选区内输入。没有独立编辑窗。
- 截图选区点击贴图，原位置出现置顶图像，自动后台 OCR。鼠标直接拖选图片中文字，松开点击“复制”或按 Ctrl+C；Shift+C 复制全部文字。Alt+拖动移动贴图，滚轮缩放，Esc 或双击非文字区域关闭。
- 取字：识别当前选区（含标注），直接写入剪贴板，不弹出 OCR 结果窗。
- 右键托盘：截图、贴图、退出。再次双击 exe 恢复托盘；如果未见图标，检查 Windows 的 ^ 溢出区。
- 运行日志：%LOCALAPPDATA%\SnapLite\app-v03.log 和 ocr.log。

## 构建

Windows x64 + .NET 10 SDK（仅构建）。退出旧程序后执行：

    powershell -ExecutionPolicy Bypass -File .\src\compile.ps1 -SmokeTest

生成 dist\SnapLite。整体复制或解压，运行无需 SDK、Python 或联网，需 .NET Framework 4.8。

CI 测试包括真实热键注册、模拟 WM_HOTKEY 路由、无主窗口、屏幕覆盖层保留选区、裁剪生成贴图、真实 OCR、字符拖选和剪贴板结果核对。真实 Explorer 图标、物理键盘和复杂多屏/DPI 场景仍需桌面验收。
