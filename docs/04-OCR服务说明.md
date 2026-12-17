# 04 OCR 服务说明

SnapLite 的图内选字由本机 Python 子进程完成，引擎是 RapidOCR（PP-OCRv6）+ ONNX Runtime。**识别不连互联网，不上传图片，不需要账号或额度**；模型在安装包的 `site-packages\rapidocr\models` 中。

`http://127.0.0.1:57321` 只是主程序和同机 OCR 子进程之间的回环 HTTP 通道，监听的是本机回环地址 `127.0.0.1`，不是在线服务。

## 一、运行时位置

| 项 | 值 |
| --- | --- |
| 运行时目录 | 项目根目录 `ocr\`（与 `SnapLite.exe` 同级） |
| 启动脚本 | `ocr\server.py` |
| 便携解释器 | `ocr\python\pythonw.exe`，Python 3.14 Windows x64，无黑框、不依赖系统 Python |
| 依赖与模型 | `ocr\python\Lib\site-packages\`（约 243 MB） |
| 监听地址 | `127.0.0.1:57321`（仅本机回环） |
| 引擎配置 | `EngineConfig.onnxruntime.intra_op_num_threads = 8` |

旧版写死在 `C:\Users\ThinkPad\AppData\Local\Programs\OcrEngine` 的独立安装已移入项目。便携运行时删除了 pip、测试/缓存、OpenCV 的 FFmpeg 视频编解码库、Pillow 的 AVIF/WebP/ImageCms 插件及未用的 tcl/tk；保留部分已做真实推理验证。

## 二、HTTP 接口

### GET /ping

探活。返回 `{"ok": true, "ready": true/false}`，`ready` 表示模型是否已加载完成。

### POST /ocr

请求体：图片二进制（PNG 等 OpenCV 可解码格式，无 multipart、无 base64）。

响应示例：

```json
{
  "ok": true,
  "ms": 412,
  "lines": [
    { "t": "识别出的文字", "b": [[x1,y1],[x2,y2],[x3,y3],[x4,y4]], "s": 0.98 }
  ]
}
```

- `t`：文本；`b`：原图像素坐标四点框；`s`：置信度。
- 失败时返回 `{"ok": false, "err": "..."}`。

### GET /shutdown

回答 `{"ok": true}` 后触发 `serve_forever` 退出，用于退出程序时清理本地 OCR 子进程。托盘不再保留手动「释放识别引擎」入口。

## 三、客户端与生命周期（OcrLocal.cs）

| 方法 | 行为 |
| --- | --- |
| `EnsureRunning()` | 探活；需要时启动本地 `pythonw.exe server.py` 并轮询等待，供 `StartOcr` 识别调用，同时清除“已释放”标记 |
| `WarmIfAllowed()` | 启动 10 秒后的后台预热；已被 `Shutdown()` 标记释放时不再重新拉起 |
| `RecognizeItems(bmp, ...)` | 位图转 PNG → `POST /ocr`（超时 120 秒）→ 解析为 `List<OcrItem>` |
| `Shutdown()` | 标记释放、请求 `/shutdown`、确认端口关闭；若超时则兜底结束本项目路径下的 `pythonw.exe` |
| `KillServer()` | 按项目运行时 `pythonw.exe` 的完整路径（或本次启动的 PID）精确结束进程，不会碰其他 Python 程序 |

要点：

- 释放后 `_lastTry` 重置，下一次真正需要 OCR 时能立刻重启服务，不会卡在 20 秒节流里。
- 退出程序最多等清理线程 7 秒；正常优雅关闭不到 1 秒，服务繁忙时仍走进程兜底。
- 不生成单文件大 exe，不做运行时解压；`SnapLite.exe` 始终直接调用同级 `ocr\` 下的便携 Python，整个文件夹可整体搬移。

当前有两条直接入口，均只调用本地 RapidOCR，不再有系统 OCR 兜底或旧结果窗：

- `PinForm.StartOcr()`：贴图后自动识别，保留坐标供鼠标逐字拖选，`Shift+C` 或菜单可复制全部。
- `CaptureForm.DoOcrCopy()`：编辑工具栏 OCR 图标，把当前截图（含标注）识别并按版面整理后直接复制到剪贴板，编辑窗不关闭。

`OcrTextLayout.GroupRows()` 负责过滤空词条、按垂直中心全序排序、动态聚类行、行内按 X 排序；`JoinLines()` 在行间加换行，同一行词条间按视觉间隙、ASCII 词连接或中英文边界补空格。贴图字符模型和两条复制路径共用这套逻辑，避免逐词条硬换行或中英文粘连。

## 四、第一次识别为什么慢

首次需要启动 Python、导入 OpenCV/ONNX 并加载模型，实测冷启动约 2～6 秒；之后单次识别约 0.5～3 秒，取决于图片大小、分辨率和 CPU。启动后 10 秒的后台预热通常会提前把常用模型加载好。

## 五、手动测试

```powershell
# 用项目内便携运行时启动（在当前项目目录执行）
.\ocr\python\pythonw.exe .\ocr\server.py

# 另开终端探活
Invoke-RestMethod http://127.0.0.1:57321/ping

# 识别整张图（换成自己的图片）
$b = [IO.File]::ReadAllBytes("C:\Windows\Web\Screen\img100.jpg")
$r = Invoke-RestMethod -Uri http://127.0.0.1:57321/ocr -Method Post -Body $b -ContentType 'application/octet-stream' -TimeoutSec 120
$r.ok; $r.ms; $r.lines.t

# 关掉服务
Invoke-RestMethod http://127.0.0.1:57321/shutdown
```

## 六、排障

| 现象 | 排查 |
| --- | --- |
| 提示「文字识别不可用：本地识别服务未能启动」 | 确认 exe 同级有 `ocr\server.py` 和 `ocr\python\pythonw.exe`；整个 `ocr\` 文件夹要与 exe 放在一起 |
| OCR 报模块导入错误 | 运行时缺文件或被裁剪坏；从完整 `ocr\` 重新打包/部署 |
| `/ping` 连不上 | 手动用 `ocr\python\python.exe ocr\server.py` 在前台运行看错误输出 |
| 端口被占 | `Get-NetTCPConnection -LocalPort 57321` 或 `netstat -ano | findstr 57321` 查进程 |
| 直接取字少空格/乱换行 | 确认运行的是约 61 KB 的最新 `SnapLite.exe`；本版已用 `OcrTextLayout` 统一整理自然段落 |
