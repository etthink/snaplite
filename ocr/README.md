# SnapLite 离线 OCR 运行时

图内选字使用 **RapidOCR（PP-OCRv6）+ ONNX Runtime**。识别完全在本机完成，不调用在线 OCR 服务，也不上传图片。`127.0.0.1:57321` 只是主程序与本机 Python 子进程之间的回环 HTTP 接口，只监听本机回环地址。

## 目录

- `server.py`：OCR 服务，接收 PNG 字节，返回文字、四点坐标和置信度。
- `python/`：便携 Python 3.14、依赖包和 ONNX 模型，约 243 MB。它不依赖系统安装的 Python；该目录体积较大，不纳入 Git。
- `requirements.txt`：运行时使用的依赖版本。

## 加载方式

项目根目录的 `SnapLite.exe` 直接使用本目录的 `ocr/python/pythonw.exe` 和 `server.py`，不打包、不解压、不联网。整个 `轻截图` 文件夹可一起搬到其他路径；不要只复制 exe。

运行时按原样随附各第三方组件；其授权文件位于 `python/LICENSE.txt`、`python/COPYING` 及 `python/Lib/site-packages/*.dist-info` 中。
