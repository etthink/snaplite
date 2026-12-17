# 轻截 SnapLite 0.3 重写预览

Windows x64 便携截图工具，C# / WinForms / .NET Framework 4.8。该分支重新实现了桌面程序入口、托盘、热键、截图选区、编辑和贴图界面，仅保留已经通过识别测试的独立纯 C# OCR 模块。

## 使用
- 解压完整发布目录，运行 SnapLite.exe。先退出 0.2 及更早版本，避免占用热键。
- 程序启动显示小控制窗口，列出实际成功注册的热键。优先 F7 截图、F8 贴图；被占用则使用界面列出的备用键。
- 可以隐藏到托盘、恢复托盘或退出；托盘图标可能位于 Windows 的 ^ 溢出区。再次运行 0.3 唤醒控制窗口。
- 截图：拖动选择，Enter 全屏，Esc 取消；显示尺寸、放大镜和 RGB。选区进入独立编辑窗。
- 编辑：矩形、椭圆、箭头、画笔、荧光笔、马赛克、文字、颜色、撤销、复制、保存、贴图、直接取字。
- 贴图：复制图片后 F8，自动本地 OCR；拖选文字，Alt 拖动移动，滚轮缩放，Ctrl+C 复制，Shift+C 复制全文，Esc 关闭。
- 识别引擎 SimdPaddleOCR / PP-OCRv6 Small，按需加载，空闲 15 秒释放，不需要 Python 或联网。
- 日志：%LOCALAPPDATA%\SnapLite\app-v03.log 和 ocr.log，不记录识别文字。

## 构建
需要 Windows x64 和 .NET 10 SDK（仅构建）。退出旧程序，在仓库根目录执行：

    powershell -ExecutionPolicy Bypass -File .\src\compile.ps1 -SmokeTest

生成 dist\SnapLite。必须保留目录中的依赖 DLL 和配置。运行只需 .NET Framework 4.8。自动测试含中英文 OCR、实际热键注册返回值、消息循环中 WM_HOTKEY 路由、NotifyIcon 对象及编辑和贴图窗口创建。模拟消息不等于键盘实测，NotifyIcon 对象创建也不证明 Explorer 实际显示图标；发布前需桌面人工验收。

## 结构
- Program.cs：正常 WinForms 主窗体、单实例唤醒、托盘和热键。
- RegionSelector.cs：冻结屏幕、框选和放大镜。
- EditorWindow.cs：标注与输出。
- PinWindow.cs：贴图、OCR 选字和复制。
- OcrLocal.cs：已验证的 C# 模型调用和文本布局。

0.3 是新交互实现，旧版的像素级样式及窗口自动吸附尚未复刻，桌面兼容性仍需测试。
