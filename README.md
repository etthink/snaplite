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

Windows 上的轻量截图 + 贴图 + 图内选字工具。托盘常驻，默认 `F1` 截图、`F3` 贴图（被占用会自动换备用键，以托盘显示为准）。贴到屏幕上的图可以直接用鼠标拖选里面的文字。

图内选字用的是**完全在本机运行的 RapidOCR**，不调用在线服务。OCR 运行时和模型已迁到项目的 `ocr\` 目录，程序直接调用它，不再提供打包成一个大 exe 的单文件版。

## 一眼看懂

| 项 | 值 |
| --- | --- |
| 程序 | `SnapLite.exe`（约 62 KB，读取同目录 `ocr\`） |
| 技术栈 | C# / WinForms（.NET Framework 4.x）；OCR 走本地 Python 子进程 |
| 识别引擎 | RapidOCR（PP-OCRv6 / ONNX Runtime，CPU），模型和依赖均在本地，不联网 |
| 截图保存 | `%USERPROFILE%\Pictures\轻截\` |
| 交互参照 | PixPin（文字即点即选，不需要组合键） |

## 快速开始

1. 双击项目根目录的 `SnapLite.exe`，图标进托盘，没有主窗口。程序与 `ocr\` 文件夹一起使用；整个 `轻截图` 文件夹可以搬到其他路径，不要只复制 exe。
2. `F1` 截图：单击选窗口，或拖拽选区 → 进入编辑态（矩形/椭圆/箭头/画笔/荧光笔/马赛克/文字）。之后**左键单击托盘图标就能截图**（不用双击），右键是菜单。
3. `F3` 贴图：把剪贴板里的图贴到屏幕上。编辑态按 `Ctrl+T` 也能直接把当前画面转成贴图。
4. 贴图后**等左上角提示「文字可直接拖选」**，鼠标移到文字上会变成 I 形光标，按住拖动即可划选，松开弹出小菜单（复制 / 全部 / 关闭）。
5. `Alt`+拖动 = 移动贴图；滚轮 = 缩放；双击空白处 = 关闭贴图。

热键是探测式注册（截图 `F1 → F7 → F9 → …`，贴图 `F3 → F8 → F10 → …`），**托盘右键菜单里显示的就是当前实际生效的键**。

## 目录结构

```
轻截图\
├─ SnapLite.exe              程序（约 62 KB，读取同目录 ocr\）
├─ ocr\                       离线 OCR 运行时
│   ├─ server.py            本地 HTTP 服务，仅监听 127.0.0.1
│   ├─ requirements.txt     实际依赖版本
│   ├─ README.md           离线运行与授权说明
│   └─ python\              便携 Python 3.14 + 依赖 + 模型（约 243 MB，不纳入 Git）
├─ README.md                 本文件
├─ docs\                     说明文档
│   ├─ 01-使用说明.md          每个功能的操作方式、快捷键、常见问题
│   ├─ 02-源码架构说明.md      类结构、字段、方法职责、坐标体系、改造入口
│   ├─ 03-编译与部署.md        编译命令、引用清单、部署步骤、调试技巧
│   ├─ 04-OCR服务说明.md       本地识别服务的接口、协议、性能与排障
│   └─ 05-设计决策与踩坑.md    为什么这样设计、被否决的方案、改代码的坑
└─ src\                      源码
    ├─ SnapLite.cs           主程序（约 2050 行，全部 UI 与交互）
    ├─ Ocr.cs                识别入口封装（本地优先，系统 OCR 兜底）
    ├─ OcrLocal.cs           本地 OCR 服务的 HTTP 客户端 + 进程管理
    ├─ compile.ps1           编译约 62 KB 的程序（用系统自带 csc.exe）
    └─ app.ico               程序图标
```

## 改代码从这里开始

| 想做的事 | 读哪份文档 / 改哪里 |
| --- | --- |
| 加一个标注工具 | `02` 第四章，`BuildBar()` + `OnMouseMove/Up` |
| 调贴图选字手感 | `02` 第五章（`BuildTextModel` / `HitCell` / `OnMouseUp`） |
| 换 OCR 引擎 | `02` 第六章，只改 `OcrWrap.Recognize` 内部分支 |
| 重新编译 | `03`，`src` 下执行 `powershell -File .\compile.ps1`，再把产物复制到项目根目录 |
| 识别服务起不来 | `04` 第六章排障 |
| 别改坏的地方 | `05` 第六章坑位清单 |

## 三条不许违反的约定

1. **贴图选字不需要按 Ctrl**：在文字上按住拖动就是划选，`Alt`+拖动才是移动贴图。上一版按 Ctrl 的设计已被否决。
2. **不保留重复入口**：截图工具栏不再有「识别文字」按钮（贴图已自动识别，全图取字用 `Shift+C`）。
3. **界面保持克制**：单行图标、无外描边、hover 只提亮。不要回到深色大背景 + 一堆双字按钮。

## 恢复与回滚

- 源码备份：`src` 同级的上一版文件不随本包分发，历史版本在开发工作目录里保留为 `*.bak`。
- 程序回滚：先结束旧进程，再用上一版 `SnapLite.exe` 覆盖；历史版本在 Git 中。
- OCR 运行时在 `ocr\python\`，原件已从旧的 `AppData\Local\Programs\OcrEngine` 迁入项目；不要只移动 exe，见 `04`。
*（内容由AI生成，仅供参考）*
