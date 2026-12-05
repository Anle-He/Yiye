# 一页 Yiye

一页 Yiye 是一个本地优先、低打扰的 Windows 书影记录应用。

它以作品为中心：一本书或一部影视只在作品库中出现一次，其下可以保留阅读或观看时的缘起与随记，以及多次完成的日期、总结与评分。

## 主要功能

- 书籍与影视作品库，支持标题、副标题、作者搜索和类别筛选
- 多次阅读或观看的完成记录，以及已有笔记和历史进度的查看
- 独立的“思绪”入口，记录每部作品的缘起与随记，随时编辑或删除
- 将单部作品的思绪导出为 OKF 0.2 Markdown 文件
- 每次完成后的四维评分，以及基于完整评分汇总的作品综合分
- 多张本地封面，用照片堆呈现同一作品的不同版本
- 记录、封面和迁移备份全部保存在本地

一页不包含账号、社交、推荐、广告或在线元数据抓取。

## 记录思绪

从侧栏「思绪」进入，按作品写下缘起或随记。记录、编辑及导出步骤见[交互说明](docs/INTERACTION.md#思绪)。

## 安装与数据

需要 Windows x64 和 [.NET 10 Desktop Runtime](https://dotnet.microsoft.com/download/dotnet/10.0)。从 [Releases](https://github.com/Anle-He/Yiye/releases) 下载 `Yiye-Setup-<版本>.exe`。安装后可从开始菜单搜索 `Yiye` 启动，并在 Windows“已安装的应用”中卸载。

默认数据目录：

```text
%LOCALAPPDATA%\Yiye
```

其中 `records.db` 保存记录，`covers` 保存封面。数据库升级前生成的备份也位于此处。可通过环境变量 `YIYE_DATA_DIR` 指定数据目录。

## 在 Codex 中查询 Yiye

首次配置时，在 PowerShell 中注册安装目录里的 MCP 启动入口。将示例中的目录替换为实际路径。默认资料库可以省略 `--database` 参数。

```powershell
codex mcp add yiye -- cmd.exe /d /s /c call '<安装目录>\mcp\launch-mcp.cmd' --database '<资料库目录>\records.db'
```

从 Yiye 左侧打开「设置」，开启「允许其他工具查询」，再打开新的 Codex 对话。Codex 会复用已保存的配置。

如果已注册的入口位于安装目录根部，请更新一次入口。关闭仍在使用旧入口的 Codex 会话后，即可完成首次迁移。后续的桌面更新可以在 MCP 查询会话运行期间进行。

接入后可以搜索作品，查询阅读或观看记录、评分、历史进度、缘起、随记。查询使用本地进程，结果会返回发起查询的客户端。默认关闭 Yiye 窗口时结束 MCP 会话。需要在后台查询时，可开启「关闭一页后仍允许查询」。关闭「允许其他工具查询」会结束已有会话。

## 从源码构建

需要 Windows 和 .NET 10 SDK：

```powershell
dotnet restore .\Yiye.slnx --locked-mode
dotnet build .\Yiye.slnx --no-restore -c Release
```

生成安装包还需要 Inno Setup 6：

```powershell
.\scripts\build-installer.ps1
```

产品边界与技术设计见 [`docs`](docs/PRODUCT.md)，发布流程见 [`docs/RELEASE.md`](docs/RELEASE.md)。

## License

[MIT](LICENSE)
