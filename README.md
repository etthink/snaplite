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

Windows 上的轻量截图工具，交互界面参照 PixPin：**只做四件事——截图、标注、贴图、直接取字**。托盘常驻，默认 `F1` 截图、`F3` 贴图（被占用会自动换备用键，以托盘显示为准）。

图内选字使用**完全在本机运行的 RapidOCR（PP-OCRv6 / ONNX Runtime）**，不调用在线服务。OCR 运行时和模型放在项目的 `ocr\` 目录，程序直接读取；不打包成大体积单文件 exe。

## 一眼看懂

| 项 | 值 |
| --- | --- |
| 程序 | `SnapLite.exe`（约 62 KB，读取同目录 `ocr\`） |
| 技术栈 | C# / WinForms（.NET Framework 4.x）；OCR 走本地 Python 子进程 |
| 识别引擎 | RapidOCR（PP-OCRv6 / ONNX Runtime，CPU），模型和依赖均在本地，不联网 |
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
- **OCR 按需启动、用完即退**：不后台预热、不常驻。每次截图取字或贴图识别时临时拉起本机 Python 子进程，识别结束立即退出并释放内存；空闲时只有约 0.9 MB 工作集的 SnapLite 托盘主进程，没有 `pythonw.exe`。
- `Alt`+拖动移动贴图；空白处拖动也可移动；滚轮缩放；双击空白处关闭；`Ctrl+C` 有选区复制文字、无选区复制图像；`Shift+C` 复制全部；`Ctrl+A` 全选识别结果；`E` 开关文字选择。
- `F3` 只把剪贴板里的**图片**贴出来并自动 OCR；不再把剪贴板文字渲染成图片。

### 截图里直接取字

编辑工具栏的「扫框＋横线」图标：立即识别当前截图（含已画标注）里的全部文字，按自然阅读顺序整理后复制到剪贴板；只需整段文字时用它。需要点选/拖选部分文字时用「贴图」，贴图会自动 OCR。

### 托盘

左键单击托盘图标＝截图，右键菜单只有：截图、从剪贴板贴图、退出。退出会注销热键、释放托盘并关闭本地 OCR 子进程。托盘由 Windows 原生接口注册，失败自动重试，Explorer 重启或重复启动时恢复。Windows 11 可能默认将图标收入 `^` 溢出区，是否常显由系统设置决定。注册失败日志：`%LOCALAPPDATA%\SnapLite\tray.log`。

## 快速开始

1. 双击项目根目录的 `SnapLite.exe`，图标进托盘，无主窗口。`SnapLite.exe` 与 `ocr\` 文件夹必须同级；整个 `轻截图` 目录可一起搬到其他路径，不要只复制 exe。
2. 按截图热键（默认 F1，本机被占用时菜单显示实际键）→ 单击窗口或拖拽选区 → 标注或直接取字。
3. 点贴图图标或 `Ctrl+T` → 等左上角提示「文字可直接拖选」→ 拖选文字并复制。
4. 保存位置：`%USERPROFILE%\Pictures\轻截\Screenshot_yyyyMMdd_HHmmss.png`。

## 目录结构

```
轻截图\
├─ SnapLite.exe              主程序（约 62 KB，读取同目录 ocr\）
├─ ocr\                       离线 OCR 运行时
│   ├─ server.py            本地 HTTP 服务，仅监听 127.0.0.1
│   ├─ requirements.txt     依赖版本
│   ├─ README.md            离线运行与授权说明
│   └─ python\              便携 Python 3.14 + 依赖 + 模型（约 243 MB，不纳入 Git）
├─ README.md                 本文件
├─ docs\                     说明文档与界面预览
└─ src\                      源码
    ├─ SnapLite.cs           主程序（全部 UI 与交互、托盘常显与空闲内存回收）
    ├─ OcrLocal.cs           本地 OCR 客户端、文本版面整理、进程生命周期
    ├─ compile.ps1           编译脚本（系统自带 csc.exe，产物约 62.5 KB）
    └─ app.ico               程序图标
```

## 已删除的附加功能

单文件打包版、独立 OCR 结果窗口、剪贴板文字转图片、贴图不透明度、贴图保存为 PNG、恢复原始大小菜单、系统 OCR 兜底、托盘「打开保存文件夹 / 释放识别引擎」等非核心入口均已移除。`ocr\python\` 与 `src\SnapLite.exe` 是本地运行/编译产物，不纳入 Git。

## 三条约定

1. **贴图取字不需要按 Ctrl**：文字上按住拖动就是划选，`Alt`+拖动才是移动。
2. **OCR 完全本地离线**：`127.0.0.1:57321` 只是程序与本机 Python 子进程的回环通道。
3. **界面保持克制**：浅色圆角、单行图标、无外描边、hover 只轻微提亮；不要退回深色大色块 + 成排双字按钮，也不再加回非核心功能。

详见 [docs](<docs/01-使用说明.md>)；界面预览见 [选区与放大镜](<docs/预览-选区放大镜.png>)、[编辑工具栏](<docs/预览-新版工具栏.png>)。
