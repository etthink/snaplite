---
AIGC:
    Label: "1"
    ContentProducer: 001191440300708461136T1XGW3
    ProduceID: 24bb845879ce21de327e7e23b0b9aee3_28c34350f9be11f1b0e9525400dc9a98
    ReservedCode1: t3Ninen6MjRvJ6G3zVa6PamEujd2zc4u4/w0UtrR/18jwi3NgQKv9lfr5dpIYNV1hxRtSq663lBD7FhGj3KMX4bIvesv3nv7FaltvzL8I7G2vt4vpKLllfUtEYe/ctw0gcxrh+HW/b37xpj/2YzyqRMHJQMZgq3TVfr0rlNKA6AJbv9AvkwB1q++7IQ=
    ContentPropagator: 001191440300708461136T1XGW3
    PropagateID: 24bb845879ce21de327e7e23b0b9aee3_28c34350f9be11f1b0e9525400dc9a98
    ReservedCode2: t3Ninen6MjRvJ6G3zVa6PamEujd2zc4u4/w0UtrR/18jwi3NgQKv9lfr5dpIYNV1hxRtSq663lBD7FhGj3KMX4bIvesv3nv7FaltvzL8I7G2vt4vpKLllfUtEYe/ctw0gcxrh+HW/b37xpj/2YzyqRMHJQMZgq3TVfr0rlNKA6AJbv9AvkwB1q++7IQ=
---

# 轻截 SnapLite

Windows 上的轻量截图工具，交互界面参照 PixPin：**只做四件事——截图、标注、贴图、直接取字**。托盘常驻，优先 `F7` 截图、`F8` 贴图（被占用会自动换备用键，以托盘显示为准）。

图内选字采用纯 C# SimdPaddleOCR（PP-OCRv6 Small），直接在内存中识别；模型随 DLL 发布，不需要 Python、HTTP 服务或原生 ONNX Runtime。

## 一眼看懂

| 项 | 值 |
| --- | --- |
| 程序 | `dist/SnapLite/SnapLite.exe`，与依赖 DLL 同目录 |
| 技术栈 | C# / WinForms / .NET Framework 4.8 |
| 识别引擎 | SimdPaddleOCR 3.0.0，PP-OCRv6 Small，CPU 离线 |
| 截图保存 | `%USERPROFILE%\Pictures\轻截\` |
| 交互参照 | PixPin：冻结框选、放大镜、贴边轻量图标栏、贴图直接选字 |

## 功能

### 截图与标注

- 全屏冻结并压暗；鼠标悬停高亮窗口并显示窗口尺寸；拖拽任意区域时显示八点手柄、`宽 × 高` 标签。
- 十字光标旁显示 PixPin 式放大镜：放大当前屏幕像素，标出当前像素格，并显示屏幕坐标和 RGB。
- 松开后进入标注，工具栏是一条贴近选区的浅色圆角单行图标栏；紧凑尺寸约 **383 × 30 px**（100% 缩放），按钮 26 px、间距 1 px。悬停显示小提示，当前工具淡蓝底＋蓝图标。
- 标注：矩形、椭圆、箭头、画笔、荧光笔、马赛克、文字；支持撤销、六色选择（默认收成一个圆点，点击展开）。
- 输出：保存 PNG、复制图像、贴图、取消；`Ctrl+Z/Ctrl+S/Ctrl+C/Ctrl+T` 保留。

### 贴图时直接取字

- 编辑态点贴图图标或按 `Ctrl+T`，当前画面（含标注）贴到屏幕上，**自动后台 OCR**。
- 识别完成后，鼠标指到文字上变成 I 形光标，**按住拖动直接逐字划选，不需要按 Ctrl**；松开弹出浅色小菜单：复制 / 全部 / 关闭。
- **OCR 按需加载**：启动不加载模型；识别在后台线程进行，同一模型可连续复用，空闲 15 秒后释放。字符位置采用 CTC 对齐估算，无法匹配时回退到原来的均分方式。
- `Alt`+拖动移动贴图；空白处拖动也可移动；滚轮缩放；双击空白处关闭；`Ctrl+C` 有选区复制文字、无选区复制图像；`Shift+C` 复制全部；`Ctrl+A` 全选识别结果；`E` 开关文字选择。
- `F3` 只把剪贴板里的**图片**贴出来并自动 OCR；不再把剪贴板文字渲染成图片。

### 截图里直接取字

编辑工具栏的「扫框＋横线」图标：立即识别当前截图（含已画标注）里的全部文字，按自然阅读顺序整理后复制到剪贴板；只需整段文字时用它。需要点选/拖选部分文字时用「贴图」，贴图会自动 OCR。

### 托盘

左键单击托盘图标＝截图，右键菜单：截图、从剪贴板贴图、运行状态、退出。退出会注销热键、释放托盘并释放 OCR 模型。托盘由 Windows 原生接口注册，失败自动重试，Explorer 重启或重复启动时恢复。Windows 11 可能默认将图标收入 `^` 溢出区，是否常显由系统设置决定。注册失败日志：`%LOCALAPPDATA%\SnapLite\tray.log`。

## 快速开始

1. 构建环境：Windows x64、.NET Framework 4.8、.NET 10 SDK（仅构建需要 SDK）。
2. 在项目根目录执行 `powershell -ExecutionPolicy Bypass -File .\src\compile.ps1 -SmokeTest`，首次构建从 NuGet 还原依赖。
3. 运行 `dist\SnapLite\SnapLite.exe`。发布时复制整个 `dist\SnapLite` 目录，不要只复制 exe。
4. F7 截图，F8 贴图；实际热键以托盘提示为准。贴图自动 OCR，拖动选字。

源码：`src/SnapLite.cs`（界面及托盘）、`src/OcrLocal.cs`（OCR）、`src/SnapLite.csproj`（依赖）、`src/compile.ps1`（编译及发布）。

本分支不提交旧版二进制或 Python 服务。完整体积、冷/热识别耗时和 Windows 托盘行为须通过构建与验收后记录。

## 已删除的附加功能

单文件打包版、独立 OCR 结果窗口、剪贴板文字转图片、贴图不透明度、贴图保存为 PNG、恢复原始大小菜单、系统 OCR 兜底、托盘「打开保存文件夹 / 释放识别引擎」等非核心入口均已移除。构建产物位于 dist，不纳入 Git。

## 三条约定

1. **贴图取字不需要按 Ctrl**：文字上按住拖动就是划选，`Alt`+拖动才是移动。
2. **OCR 完全本地离线**：图片直接交给 C# 推理库，无网络端口。
3. **界面保持克制**：浅色圆角、单行图标、无外描边、hover 只轻微提亮；不要退回深色大色块 + 成排双字按钮，也不再加回非核心功能。

详见 [docs](<docs/01-使用说明.md>)；界面预览见 [选区与放大镜](<docs/预览-选区放大镜.png>)、[编辑工具栏](<docs/预览-新版工具栏.png>)。


Beta 2 启动时显示简洁状态窗，列出实际注册的热键（优先 F7/F8），可以截图、贴图、恢复托盘、查看日志及隐藏。若托盘不可用，保留状态窗作为操作入口。请先退出所有旧版 SnapLite 进程再启动新版本。
