# 一页 Yiye

一页是一款 Windows 应用，用来记录读过的书、看过的影视，以及阅读和观看途中写下的思绪。

## 安装

需要 Windows x64 和 .NET 10 Desktop Runtime。下载文件名以 `Yiye-Setup` 开头的安装包并运行。 [下载安装包](https://github.com/Anle-He/Yiye/releases/latest) · [.NET 10 下载](https://dotnet.microsoft.com/download/dotnet/10.0)

## 开始记录

- 点「添加作品」，选书籍或影视，输入标题即可保存。
- 读完或看完后，在作品详情记录日期和可选评分。重读或重看时，在同一部作品下再记一次。
- 途中想到的内容可以写进「思绪」。每部作品的缘起和随记都可以导出为 Markdown。

从首页封面进入最近完成的作品，也可以在作品库搜索、按评分排序或按月浏览。 [使用说明](docs/INTERACTION.md)

记录和封面默认保存在本机的 `%LOCALAPPDATA%\Yiye`。

## 从源码构建

用当前源码生成的安装包装好一页后，可在设置中启用本机 MCP 查询。 [构建步骤](docs/RELEASE.md#本地构建) · [Codex 查询配置](docs/INTERACTION.md#在-codex-中查询)
