# 04 本地 OCR 说明

引擎：Sdcb.SimdPaddleOCR 3.0.0；ChineseV6Small 模型 1.0.0。模型内嵌于模型程序集，运行不下载文件。

两条入口保持不变：截图工具栏直接取字并复制；贴图自动 OCR，支持直接拖动选字。后台线程把 Bitmap 转为 BGR24 内存，直接调用 PaddleOcrAll.Run，映射文字、四点坐标、置信度与 CTC 字符估算框。字符框无法与文字逐字对齐时保留原有均分逻辑。文本行排序与拼接仍由 OcrTextLayout 负责。

不启动 Python、不编码 PNG、不启用 HTTP 或 JSON。首次调用加载模型，连续请求共用模型，空闲 15 秒后 Dispose。退出时释放模型。日志位于 %LOCALAPPDATA%\SnapLite\ocr.log（仅记录耗时、数量、错误，不记录识别文字）。模型释放后的内存以实际测量为准。

运行编译脚本的 -SmokeTest 可在无托盘窗口条件下测试中英文识别、字符坐标和冷/热耗时。完整中文小字准确率、真实截图延迟及 UI 交互仍需 Windows 验收。

上游：https://github.com/sdcb/SimdPaddleOCR
