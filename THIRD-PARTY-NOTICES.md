# 译读随包组件

下表对应 0.5.6 的 Windows x64 自包含包。解压后打开 `Notices` 目录，`ThirdParty.txt` 列出构建时解析到的版本与版权信息。更新依赖后请以该版本随包文件为准。

| 组件 | 本版版本 | 用途与随包许可 |
| --- | --- | --- |
| Microsoft.NETCore.App.Runtime.win-x64 | 10.0.16 | .NET 运行时。见 `Runtime-LICENSE.txt` 和 `Runtime-NOTICES.txt` |
| Microsoft.WindowsDesktop.App.Runtime.win-x64 | 10.0.16 | WPF 桌面界面及原生渲染支持。见 `Desktop-LICENSE.txt` |
| Microsoft.Data.Sqlite、Microsoft.Data.Sqlite.Core | 10.0.16 | 学习本数据库访问，MIT。见 `ThirdParty.txt` |
| SQLitePCLRaw.bundle_e_sqlite3、SQLitePCLRaw.core、SQLitePCLRaw.lib.e_sqlite3、SQLitePCLRaw.provider.e_sqlite3 | 2.1.14 | SQLite 绑定和原生库分发。Copyright 2014–2024 SourceGear, LLC. 见 `Apache-2.0.txt` |
| SQLite 引擎 | 随上述原生库包提供 | `e_sqlite3.dll` 中的 SQLite 核心代码，见 [SQLite 官方公有领域说明](https://www.sqlite.org/copyright.html) |

运行时和托管依赖有一部分合并在 `ScreenLingo.exe` 中。请保留同目录原生 DLL 和完整的 `Notices` 文件夹。

`GlassBackdrop.dll` 由本工程源码编译。第三方 Agent CLI、在线模型和账号均由用户自行选择，未随应用分发。译读原创代码和文档采用 [MIT 许可证](LICENSE)，Logo 和图标的使用范围见[品牌说明](BRANDING.md)。
