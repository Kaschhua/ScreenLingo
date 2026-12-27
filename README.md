<p align="center">
  <img src="src/ScreenLingo/Assets/ScreenLingo.png" width="84" alt="译读图标">
</p>

<h1 align="center">译读 · ScreenLingo</h1>

<p align="center">
  框选屏幕上的外文，先读中文译文，再展开想学的那一句。<br>
  Windows x64 · 免安装 · 简体中文译文
</p>

<p align="center">
  <strong><a href="https://github.com/Kaschhua/ScreenLingo/releases/latest/download/ScreenLingo-latest-win-x64.zip">下载 Windows x64 免安装包</a></strong>
  &nbsp; · &nbsp; <strong><a href="https://www.bilibili.com/video/BV18J2EzNEVg/">▶ B 站视频演示</a></strong>
  &nbsp; · &nbsp; <a href="https://github.com/Kaschhua/ScreenLingo/releases">版本与校验文件</a>
  &nbsp; · &nbsp; <a href="docs/GUIDE.md">使用指南</a>
  &nbsp; · &nbsp; <a href="https://github.com/Kaschhua/ScreenLingo/issues">问题反馈</a>
</p>

译读可以翻译网页、论文、漫画或游戏里无法直接复制的文字。拖出一个矩形即可翻译，也可以固定字幕或对话框的位置，翻页后按一次快捷键读取新内容。

> **使用前请准备翻译服务。** 选择支持图片输入的 API，或已安装并登录的兼容 Agent CLI。译读不附带模型账号或额度。连接测试、翻译和讲解可能产生费用。

<table>
<tr>
<td width="50%" valign="top">
<strong>速读</strong> · 单句直接看中文，段落逐句对照。<br><br>
<img src="docs/screenshots/paragraph-quick.png" alt="速读模式下三句日文及对应中文译文" width="100%"><br><br>
<strong>精简模式</strong> · 收起译文，只留下工具栏。<br><br>
<img src="docs/screenshots/glass-toolbar.png" alt="玻璃主题下收起译文的精简工具栏" width="100%">
</td>
<td width="50%" valign="top">
<strong>学习</strong> · 展开一句，查看注音、语法和例句。<br><br>
<img src="docs/screenshots/paragraph-open.png" alt="学习模式下点开第二句，查看日语「持っていく」的用法和例句" width="100%">
</td>
</tr>
</table>

界面使用内置示例。实际译文、讲解质量和等待时间取决于选区与所用模型。

## 第一次翻译

1. **解压启动**　下载上方的 `ScreenLingo-latest-win-x64.zip`，右键选择「全部解压」，打开 `ScreenLingo` 文件夹，双击 `ScreenLingo.exe`。请保留同目录的 DLL。已包含 .NET 10 和 SQLite，无需另装开发环境。GitHub 的「Code → Download ZIP」只提供源码。
2. **选择服务**　点击齿轮进入「翻译服务」。使用 API 时填入 HTTPS 服务基址、密钥和可读图的模型名称。使用 Agent CLI 时选择本机工具。点击「测试连接」，成功后点击「保存设置」。[查看配置示例](docs/GUIDE.md#设置)
3. **框选文字**　选「速读」或「学习」，按 <kbd>Ctrl</kbd> + <kbd>Alt</kbd> + <kbd>T</kbd>，在同一块屏幕上拖出矩形，松开即可。按 <kbd>Esc</kbd> 可取消框选。

| 你想做什么 | 操作 |
| --- | --- |
| 每次翻译不同位置 | 保持「固定翻译区域」关闭，按 `Ctrl + Alt + T` 重新框选 |
| 反复翻译同一个对话框 | 打开「固定翻译区域」，按 `Ctrl + Alt + R` 定位。翻页后按 `Ctrl + Alt + T` 重新取图 |
| 补充人名、术语或阅读语境 | 点击标题栏「＋ 阅读背景」，写一句可选说明。下次新截图开始生效 |
| 把刚读到的内容学下来 | 切换到学习模式，点词汇或语法旁的 ☆，把原句和讲解一起存进学习本 |

## 把词汇和语法留在原句里

例如读到「雨が降りそうなので、傘を持っていこう」，可以分别收藏「傘」和「～そうだ」。下次遇到同一用法，还可以追加例句。学习本支持按实际收藏的语言筛选、记录掌握程度和个人笔记，并可导出 JSON 备份、CSV 或 Anki TSV。

<p align="center">
  <img src="docs/screenshots/library-grammar.png" width="45%" alt="学习本按语言和掌握程度筛选语法">
  &nbsp;
  <img src="docs/screenshots/library-example.png" width="45%" alt="语法详情中的原句、译文和个人笔记">
</p>

[学习偏好](docs/GUIDE.md#学习偏好) · [备份与换机](docs/GUIDE.md#学习本备份与迁移) · [单屏玻璃外观](docs/GUIDE.md#单屏阅读与柔雾玻璃) · [常见问题](docs/GUIDE.md#排查)

## 隐私与兼容性

- 目前仅提供 Windows x64 版。已在 Windows 11 双屏环境测试。竖排、小字、特殊字体可能识别错误，受保护画面或独占全屏可能无法截图。[验收范围](docs/M4.0.5-REPORT.md)
- 主动翻译时，选区图片会交给你选择的服务。学习模式另发文字，启用的阅读背景也会随请求发送。请避开私人信息。API 密钥保存在 Windows 凭据管理器，阅读背景、学习本和备份在本机明文保存。[隐私说明](PRIVACY.md)
- 公开反馈请使用虚构示例。不要上传密钥、私人截图、配置文件或学习本。涉及安全问题请看[安全反馈说明](SECURITY.md)。

## 开发与授权

[从源码构建与测试](docs/BUILD.md) · [工程计划](docs/PLAN.md) · [版本与恢复](docs/WORKFLOW.md) · [第三方组件](THIRD-PARTY-NOTICES.md)

原创代码与文档使用 [MIT 许可证](LICENSE)。译读 Logo 和应用图标另行保留权利，详见[品牌说明](BRANDING.md)。
