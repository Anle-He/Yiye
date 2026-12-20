# 一页 Yiye

一页是 Windows 上的个人书影记录工具。无需账号，可离线使用。

## 安装与使用

安装 [.NET 10 桌面运行时（Windows x64）](https://dotnet.microsoft.com/zh-cn/download/dotnet/10.0)，再从[发布页](https://github.com/Anle-He/Yiye/releases/latest)下载并运行 `Yiye-Setup-<版本>.exe`。也可完整解压 `Yiye-<版本>-win-x64.zip` 后运行 `Yiye.App.exe`。

- 点「添加作品」，选择书籍或影视，填入标题即可保存。
- 在「思绪」里随时写下缘起和随记，点「导出思绪」可按作品导出为 Markdown。
- 读完或看完后，在详情页点「记一次阅读」或「记一次观看」。评分可留空，重读或重看时在同一部作品下再记一次。
- 首页展示最近完成的作品，作品库支持搜索和按月回顾。

[资料目录](docs/ARCHITECTURE.md#存储与查询)默认为 `%LOCALAPPDATA%\Yiye`。`records.db` 保存作品、记录和思绪，`covers` 存放封面。

## 试用源码版

与 [v0.1.4 发布包](https://github.com/Anle-He/Yiye/releases/tag/v0.1.4) 相比，源码版增加了按评分排序和[标签筛选](docs/INTERACTION.md#标签)。每个标签都能自选印样。在封面视图选中单个标签时，已评分的作品会显示 S、A、B、C 档。书籍和影视分开计算。

> **升级前请退出一页并备份整个资料目录。** 源码版默认沿用已有资料库，首次打开会将旧库升级到第 6 版。v0.1.4 发布包和只支持第 5 版的旧程序都无法打开升级后的资料库。

仅试用时，退出一页后在仓库根目录用 PowerShell 执行以下命令。需要 .NET 10 SDK，每次运行都会创建独立的临时库。

```powershell
$trial = Join-Path $env:TEMP "Yiye-$([guid]::NewGuid())"
dotnet run --project .\src\Yiye.App -c Release --environment "YIYE_DATA_DIR=$trial"
```

如需用 Codex 只读查询资料库，请先[构建并安装源码版](docs/RELEASE.md#本地构建)，再[授权并配置 MCP](docs/INTERACTION.md#在-codex-中查询)。

[使用说明](docs/INTERACTION.md) · [评分规则](docs/PRODUCT.md#阅读与观看) · [MIT 许可](LICENSE)
