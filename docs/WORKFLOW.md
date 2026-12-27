# 译读的本地版本管理

## 分支与版本

- `main` 保存稳定版本，`develop` 用于日常开发。功能较大时从 `develop` 创建 `codex/功能名` 分支。
- 功能完成后构建并测试，合并进 `develop`。发布前检查 `git status` 和差异，确认所有参与构建的源码都已提交，随后将 `main` 快进到验收通过的提交。
- 正式发布使用项目文件中的 Version 创建带说明的 Git 标签，例如 M3.12 对应 `v0.4.12`。不移动已有标签。发布完成后回到 `develop`。
- [工程计划](PLAN.md) 和各阶段报告集中放在本目录。历史报告中出现的旧版路径仅用于记录。

## 本地发布

按 [README](../README.md) 构建并执行 `packaging/Publish-Windows.ps1`。脚本从干净目录生成 `artifacts/ScreenLingo-latest-win-x64.zip` 和同名 `.sha256` 文件，校验后才替换压缩包。默认使用正常 NuGet 还原。仅在已缓存全部依赖时使用 `-Offline`，该模式跳过在线漏洞审计。测试预览放在 `artifacts/checks`。发布文件和测试结果不纳入 Git。

打包不影响正在运行的实例。更新本机程序时，先退出译读，将 ZIP 解压到空目录，用其中完整的 `ScreenLingo` 目录替换 `artifacts/latest`，保留固定路径 `artifacts/latest/ScreenLingo.exe`。不要混用旧版 DLL。确认新版可启动后只保留最新版。项目许可、图标授权说明和第三方许可放在包内 `Notices` 目录。

### GitHub 发布

1. 核对项目版本号、标签和 `docs/releases` 中的发行说明。在干净的已提交版本上构建，确认 EXE 产品版本中的提交号与标签对应。
2. 只推送已验收的分支和本次标签。创建 Release 草稿，上传 `ScreenLingo-latest-win-x64.zip` 及同名 `.sha256`，保持附件名称稳定，便于首页的下载链接持续有效。
3. 核对附件大小及摘要，将 ZIP 的 SHA-256 写入发行说明。发布后用未登录的请求检查下载、校验文件与版本指向。不要把发布包或个人配置提交到源码目录。

在开发机运行 `./packaging/Publish-Windows.ps1 -Offline -VerifyOnly` 可以只验证临时候选包，不替换当前 ZIP。正式打包也会运行相同的独立脚本。

### 在另一台 Windows x64 电脑上离线复验

将可信来源的 ZIP、同名 `.zip.sha256` 和 [Test-WindowsPackage.ps1](../packaging/Test-WindowsPackage.ps1) 放在同一目录。用普通用户打开 64 位 Windows PowerShell 5.1 或 PowerShell 7，进入该目录执行以下命令。脚本适用于 0.5.5 起的版本，运行检查不需要源码、SDK、模型账号或网络。普通用户直接解压使用，无需先运行脚本。

```powershell
.\Test-WindowsPackage.ps1 -Zip .\ScreenLingo-latest-win-x64.zip
```

脚本先核对 SHA-256，摘要不一致时立即停止。它把 ZIP 解压到含中文与空格的临时路径，将子进程工作目录设在程序目录外，把 PATH 限制到系统目录，将 .NET 搜索路径指向不存在的位置。先在临时副本模拟缺少玻璃组件和 SQLite，随后连续执行两次正常自检。每次检查宿主日志，确认核心库和 WPF 来自包内，并比对运行前后的程序文件。最后一行以 `PASS SHA-256` 开头即通过。摘要仅用于比对文件，下载来源也需要核实。

如果只想定位自检失败的环节，在解压后的程序目录执行以下命令。

```powershell
$check = Start-Process -FilePath .\ScreenLingo.exe -ArgumentList '--check-package' -WindowStyle Hidden -Wait -PassThru
$check.ExitCode
```

| 退出码 | 检查内容 |
| --- | --- |
| 0 | 所有阶段通过 |
| 10 / 11 | x64 进程 / WPF 图标与测试图片渲染 |
| 12 / 13 | 玻璃组件导出 / SQLite 读写和重新打开 |
| 14 | 临时配置的首次加载、保存、重读和模拟密钥状态 |
| 15 | 主窗口与 API 设置页资源、配置回填 |
| 16 | 词汇和语法的备份、迁移及恢复点 |

在全新系统验证时，记录系统版本、缩放比例和是否安装过 .NET。脚本通过后再正常启动，确认首次翻译提示、中文和日文显示、框选与关闭重开。自检不注册热键、不发起翻译、不读写个人配置或学习本。它无法替代真实桌面操作，也无法证明机器未安装全局运行时。

Git 历史始于 M2.7（`v0.3.7`）。M3.0 至 M3.12 分别对应 `v0.4.0` 至 `v0.4.12`。M3.12 现存安装包版本信息指向 f711a70，发布时工作区的六个外观文件已补录在 d6b1ac9，故 v0.4.12 指向后者。更早的 M0 至 M2.6 只有报告，不能从当前 Git 还原各自的源码。

查看历史版本可使用独立工作树，避免影响正在进行的开发。

```powershell
git tag --sort=version:refname
git worktree add --detach ../ScreenLingo-review v0.4.11
```

## 备份与换机

尚未推送的提交只在本地。可定期在工程外创建新备份并复制到另一块磁盘。以下命令在仓库根目录执行，备份只包含已提交的分支和标签。

```powershell
$bundle = "../ScreenLingo-$(Get-Date -Format yyyyMMdd-HHmmss).bundle"
git bundle create $bundle --branches --tags HEAD
git bundle verify $bundle
```

换机时将备份文件放在目标父目录，使用实际文件名代替示例名。

```powershell
git clone -b main ./ScreenLingo.bundle translation
Set-Location translation
git switch develop
```

宣传片工程 `yidu-reel` 单独保存。学习本请使用应用内的备份功能，偏好、Windows 凭据、CLI 登录状态和发布包不会随 Git 迁移。
