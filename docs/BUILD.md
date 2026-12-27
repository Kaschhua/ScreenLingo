# 从源码构建和测试译读

[回到首页](../README.md) · [版本与恢复](WORKFLOW.md) · [Windows 兼容性验收](M4.0.5-REPORT.md)

在项目根目录使用 Windows PowerShell 或 PowerShell 7，要求 .NET 10 SDK、Visual Studio 2022 C++ x64 工具集与 Windows 11 SDK。后两项用于编译玻璃组件，运行发布包无需安装。首次构建需要通过 NuGet 还原 Microsoft.Data.Sqlite 及依赖。

```powershell
dotnet restore ScreenLingo.slnx -m:1
dotnet build ScreenLingo.slnx -c Release --no-restore -m:1
.\tests\ScreenLingo.Checks\bin\Release\net10.0-windows\ScreenLingo.Checks.exe
.\packaging\Publish-Windows.ps1
```

脚本在 `artifacts` 下生成经过解压验证的 ZIP 和同名 `.sha256` 校验文件。首次发布需要从 NuGet 获取运行时包，缓存齐全时可加 `-Offline`。只验证候选包可加 `-VerifyOnly`。解压后的程序支持 `--check-package` 离线自检。也可以将 ZIP、校验文件和独立脚本复制到无 SDK 的 Windows x64 电脑，按[离线复验说明](WORKFLOW.md#在另一台-windows-x64-电脑上离线复验)操作。

## 测试参数

默认只做离线检查。以下参数每次只传一个。带有在线服务的检查可能产生费用。

项目首页和使用指南只引用 `docs/screenshots` 中审核过的示例。历史报告的本地预览文件名保留在 Markdown 源码注释中，可用 `--preview` 在本机重新生成当前版本的界面。发布前检查示例中有无个人路径、密钥、真实学习笔记或私人截图。

- `--preview` 验证多句对照、讲解补充、两档学习界面、例句、独立折叠与切换请求数，并用模拟 HTTP 验证 DeepSeek 测试按钮，并渲染窗口内容到 `artifacts/checks`，不截取桌面。
- `--paragraph-desktop` 在独立窗口用内置样本验证速读逐句对照、模式切换和讲解重试，无需实际截图和翻译服务。
- `--selection-desktop` 用测试色块检查两种选区、快捷键处理、边框显隐、取消和偏好恢复。使用模拟引擎，不写入或发送截图。
- `--desktop` 短暂显示测试窗口，在本机注册测试热键，检验框选、四种边框样式的定位与穿透、截图像素、焦点、设置与重开。如果出现焦点测试提示，请在 15 秒内点击红色测试窗口一次，等待测试结束。画面只作内存像素校验，不发送给模型或写入磁盘。
- `--compact-desktop` 验证精简模式工具栏和译文的收起、恢复、跟随内容调整高度。
- `--service-prompt` 验证未配置服务时静默启动、取消提示和打开设置，不提交模型任务。
- `--vault` 在当前用户的 Windows 凭据管理器中为两个临时随机地址创建测试条目，验证隔离、删除和切回 CLI，随后清理。
## 在线检查

- `--connection` 用 Codex CLI 在线翻译设置页的内置图片，消耗一次账户额度。
- `--paragraph-live` 用 Codex CLI 验证同一行两句日文的分句、翻译、语法和例句，仅提交程序生成的图片及相应学习文本，使用两次账户额度。
- `--lesson-live` 通过 Codex CLI 联网验证一条内置日文及中文译文的讲解，使用一次账户额度，不截屏。
- `--live` 联网调用 Codex。只提交程序生成的三张测试图和一份文本讲解请求，不访问桌面。会消耗账户额度。
