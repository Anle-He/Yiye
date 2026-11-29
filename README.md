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

一页不包含账号、社交、推荐、广告或在线元数据抓取。当前版本为 `0.1.3` 开发预发布版。

## 记录思绪

从左侧“思绪”选择已有作品，或添加一部作品开始记录。缘起是一段可以随时修改、清空的自由文本；随记只需填写正文，日期默认当天，也可以补充章节、页码等位置。思绪与完成记录、评分分别保存，可以在阅读或观看途中随时记下一句话。

思绪列表只展示已有缘起或随记的作品，最近更新的排在前面。作品详情与对应思绪页可以相互跳转；在思绪页点击“导出”，选择本地路径即可得到包含作品信息、缘起与随记的单个 Markdown 文件。导出不自动同步 StoryLand。

## 安装与数据

需要 Windows x64 和 [.NET 10 Desktop Runtime](https://dotnet.microsoft.com/download/dotnet/10.0)。从 [Releases](https://github.com/Anle-He/Yiye/releases) 下载 `Yiye-Setup-<版本>.exe`。安装后可从开始菜单搜索 `Yiye` 启动，并在 Windows“已安装的应用”中卸载。

默认数据目录：

```text
%LOCALAPPDATA%\Yiye
```

其中 `records.db` 保存记录，`covers` 保存封面；数据库升级前生成的备份也位于此处。需要更换位置时，可以设置环境变量 `YIYE_DATA_DIR`，原有的 `QUIETSHELF_DATA_DIR` 仍可用。如果旧目录已有数据库且新目录还没有数据库，应用会继续读取旧库。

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
