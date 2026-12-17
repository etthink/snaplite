# CI / Codex 验收

轻截：push、pull_request 和手动运行触发 GitHub Actions。仅使用临时 runner，不接触生产站、生产数据库、真实邮件或个人文件。

Windows .NET Framework 实际编译、OCR 排序回归、Python 语法；上传临时构建产物。Codex 在真实 Windows 桌面验收托盘图标、热键、截图、贴图、OCR 模型、剪贴板和退出，不用无人值守 runner 的 GUI 替代。

CI 失败必须检查实际日志；CI 通过只说明此处列出的检查通过，不代表真实环境验收。Codex 本地验收后才发布，不自动部署。
