# 译读的本地版本管理

## 分支与版本

- `main` 保存稳定版本，`develop` 用于日常开发。功能较大时从 `develop` 创建 `codex/功能名` 分支。
- 功能完成后构建并测试，合并进 `develop`。发布前检查 `git status` 和差异，确认所有参与构建的源码都已提交，随后将 `main` 快进到验收通过的提交。
- 正式发布使用项目文件中的 Version 创建带说明的 Git 标签，例如 M3.12 对应 `v0.4.12`。不移动已有标签。发布完成后回到 `develop`。
- [工程计划](PLAN.md) 和各阶段报告集中放在本目录。历史报告中出现的旧版路径仅用于记录。

## 本地发布

关闭已运行的译读，按 [README](../README.md) 进行构建。固定启动路径为 `artifacts/latest/ScreenLingo.exe`，压缩包为 `artifacts/ScreenLingo-latest-win-x64.zip`。仅保留当前版本。更新前检查旧依赖和说明文件，避免残留。测试预览放在 `artifacts/checks`。发布文件和测试结果不纳入 Git。

Git 历史始于 M2.7（`v0.3.7`）。M3.0 至 M3.12 分别对应 `v0.4.0` 至 `v0.4.12`。M3.12 现存安装包版本信息指向 f711a70，发布时工作区的六个外观文件已补录在 d6b1ac9，故 v0.4.12 指向后者。更早的 M0 至 M2.6 只有报告，不能从当前 Git 还原各自的源码。

查看历史版本可使用独立工作树，避免影响正在进行的开发。

```powershell
git tag --sort=version:refname
git worktree add --detach ../ScreenLingo-review v0.4.11
```

## 备份与换机

项目仅使用本地 Git。定期在工程外创建新备份并复制到另一块磁盘。以下命令在仓库根目录执行，备份只包含已提交的分支和标签。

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
