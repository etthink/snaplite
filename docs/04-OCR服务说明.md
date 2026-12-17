# 04 OCR 服务说明

SnapLite 的图内选字由本机 Python 子进程完成，引擎是 RapidOCR（PP-OCRv6）+ ONNX Runtime。**识别不连互联网，不上传图片，不需要账号或额度**；模型在安装包的 `site-packages\rapidocr\models` 中。

`http://127.0.0.1:57321` 只是主程序和同机 OCR 子进程之间的回环 HTTP 通道，监听的是本机回环地址 `127.0.0.1`，不是在线服务。

## 一、运行时位置

| 项 | 值 |
| --- | --- |
| 源码版运行时目录 | 项目根目录 `ocr\`（exe 同级） |
| 启动脚本 | `ocr\server.py` |
| 便携解释器 | `ocr\python\pythonw.exe`，Python 3.14 Windows x64，无黑框、不依赖系统 Python |
| 依赖与模型 | `ocr\python\Lib\site-packages\`（约 243 MB） |
| 监听地址 | `127.0.0.1:57321`（仅本机回环） |
| 引擎配置 | `EngineConfig.onnxruntime.intra_op_num_threads = 8` |
| 单文件发行版 | `dist\SnapLite.exe` 内嵌本目录的压缩包，首次 OCR 或启动预热时解压到 `%LOCALAPPDATA%\SnapLite\ocr-runtime-1\` |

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

回答 `{"ok": true}` 后触发 `serve_forever` 退出，用于托盘「释放识别引擎」和退出程序。

## 三、客户端与生命周期（OcrLocal.cs）

| 方法 | 行为 |
| --- | --- |
| `EnsureRunning()` | 探活；需要时启动本地 `pythonw.exe server.py` 并轮询等待，供 `StartOcr` 识别调用，同时清除“已释放”标记 |
| `WarmIfAllowed()` | 启动 10 秒后的后台预热；用户若已点「释放识别引擎」，不再重新拉起 |
| `RecognizeItems(bmp, ...)` | 位图转 PNG → `POST /ocr`（超时 120 秒）→ 解析为 `List<OcrItem>` |
| `Shutdown()` | 标记释放、请求 `/shutdown`、确认端口关闭；若超时则兜底结束本项目路径下的 `pythonw.exe` |
| `KillServer()` | 按项目运行时 `pythonw.exe` 的完整路径（或本次启动的 PID）精确结束进程，不会碰其他 Python 程序 |

要点：

- 释放后 `_lastTry` 重置，下一次真正需要 OCR 时能立刻重启服务，不会卡在 20 秒节流里。
- 退出程序最多等清理线程 7 秒；正常优雅关闭不到 1 秒，服务繁忙时仍走进程兜底。
- 单文件版提取目录带修订号，解压完成前不写 `.ready` 标记；下次启动看到标记直接复用。解压源是 exe 内嵌的 ZIP，不产生外网请求。

`OcrWrap.Recognize` 是旧的识别结果窗口使用的入口：先调 `LocalOcr`，失败再试 Windows 自带 OCR。当前贴图选字必须拿到坐标，所以 `PinForm.StartOcr` 直接调 `LocalOcr.RecognizeItems`，不会走没有字符坐标的系统 OCR。

## 四、第一次识别为什么慢

- 源码版：首次需要启动 Python、导入 OpenCV/ONNX 并加载模型，实测冷启动约 2～6 秒；之后单次识别约 0.5～3 秒，取决于图片大小、分辨率和 CPU。
- 单文件版：**第一次**还要把约 98 MB 的压缩包解压成约 243 MB 的运行时（几千个文件），在本次测试机上从启动到 `/ping` 就绪共约 34 秒（含程序启动后 10 秒的延迟预热）。只发生一次，之后直接复用 `%LOCALAPPDATA%\SnapLite\ocr-runtime-1\`。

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
| 提示「文字识别不可用：本地识别服务未能启动」 | 确认 exe 同级有 `ocr\server.py` 和 `ocr\python\pythonw.exe`（源码版），或 `%LOCALAPPDATA%\SnapLite\ocr-runtime-1\` 完整（单文件版）；删掉错误的解压目录后重启会重新解压 |
| OCR 报模块导入错误 | 运行时缺文件或被裁剪坏；从完整 `ocr\` 重新打包/部署 |
| `/ping` 连不上 | 手动用 `ocr\python\python.exe ocr\server.py` 在前台运行看错误输出 |
| 端口被占 | `Get-NetTCPConnection -LocalPort 57321` 或 `netstat -ano | findstr 57321` 查进程 |
| 释放后要等很久才识别 | 本版已修复；确认运行的是新编译的 59 KB 源码版或 98 MB 单文件版 |
| 单文件版旧版本报错 | 删除 `%LOCALAPPDATA%\SnapLite\ocr-runtime-1\` 再运行；本版修订号为 `1` |
