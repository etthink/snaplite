# 04 OCR 服务说明

SnapLite 的文字识别不在 exe 里，而是交给一个独立的 Python 常驻服务。这样做的好处：C# 端保持 54 KB 单文件、识别引擎可独立升级、引擎崩了不影响截图主功能。

## 一、服务信息

| 项 | 值 |
| --- | --- |
| 服务目录 | `C:\Users\ThinkPad\AppData\Local\Programs\OcrEngine` |
| 启动脚本 | `server.py` |
| Python 解释器 | `venv\Scripts\pythonw.exe`（pythonw，无黑框） |
| 监听地址 | `127.0.0.1:57321`（仅本机，不对外开放） |
| 引擎 | RapidOCR（PP-OCRv6，ONNX Runtime，CPU） |
| 线程数 | `EngineConfig.onnxruntime.intra_op_num_threads = 8` |

## 二、HTTP 接口

### GET /ping

探活。返回 `{"ok": true, "ready": true/false}`，`ready` 表示引擎是否已加载完成（首次加载约 1～3 秒）。

### POST /ocr

请求体：**图片二进制**（PNG / JPEG 等可直接被 OpenCV 解码的格式，无 multipart、无 base64）。

响应：

```json
{
  "ok": true,
  "ms": 412,
  "lines": [
    { "t": "识别出的文字", "b": [[x1,y1],[x2,y2],[x3,y3],[x4,y4]], "s": 0.98 }
  ]
}
```

- `t` 文本、`b` 四点框（**原图像素坐标**）、`s` 置信度
- 失败时返回 `{"ok": false, "err": "..."}`

### GET /shutdown

优雅退出（关掉 `serve_forever`），用于托盘菜单「释放识别引擎」。

## 三、客户端实现（OcrLocal.cs）

| 方法 | 说明 |
| --- | --- |
| `IsUp(timeoutMs)` | 打 `/ping`，返回体里含 `"ok"` 即认为在跑 |
| `EnsureRunning()` | 若不在跑，用 `pythonw.exe server.py` 拉起（工作目录设为 `Root`），然后轮询等待就绪 |
| `RecognizeItems(bmp, ...)` | 位图转 PNG 字节 → `POST /ocr`（超时 120 秒）→ `JavaScriptSerializer` 解析成 `List<OcrItem>` |
| `Shutdown()` | 调 `/shutdown`，超时 1.5 秒 |

`OcrItem` 结构：`Text`、`Box`（四点）、`Bounds`（外接矩形）、`Score`。

`OcrWrap.Recognize` 是上层统一入口：优先走 `LocalOcr`；本地服务不可用时回退 Windows 自带 `Windows.Media.Ocr`（`RecognizeSystem`），此时只有文字、没有高质量坐标，选字精度会下降。

## 四、第一次识别为什么慢

引擎加载在服务启动时进行（`main()` 里已提前用后台线程预热 `get_engine()`），但**服务本身只在需要时才拉起**：

- 程序启动后 10 秒会 `WarmOcr()` 后台预热，避免和开机争资源
- 若用户在此之前就贴图，第一次识别要等引擎加载，约 1～3 秒
- 之后每次识别约 0.5～1.5 秒（取决于图片大小）

内存占用约 40 MB（引擎常驻）。不想占内存就在托盘菜单点「释放识别引擎」，下次识别会自动重新拉起。

## 五、手动测试

```powershell
# 探活
Invoke-RestMethod http://127.0.0.1:57321/ping

# 直接识别一张图
$b = [IO.File]::ReadAllBytes("C:\Windows\Web\Screen\img100.jpg")
$r = Invoke-RestMethod -Uri http://127.0.0.1:57321/ocr -Method Post -Body $b -ContentType 'application/octet-stream'
$r.ok; $r.ms; $r.lines.Count

# 关掉服务
Invoke-RestMethod http://127.0.0.1:57321/shutdown
```

## 六、故障排查

| 现象 | 排查 |
| --- | --- |
| `/ping` 连不上 | 看进程里有没有 `pythonw.exe`；手动在 `OcrEngine` 目录跑 `venv\Scripts\python.exe server.py` 看报错 |
| 报 `rapidocr` 相关异常 | venv 环境损坏，需重装：`venv\Scripts\pip install rapidocr onnxruntime opencv-python numpy` |
| 识别结果为 0 条 | 图片太小或纯背景；也可能该图语言不在模型范围 |
| 端口被别的程序占用 | `netstat -ano | findstr 57321` 查占用进程 |
| SnapLite 提示「文字识别不可用」 | 走的是系统 OCR 兜底或彻底失败，按上面顺序查服务 |
