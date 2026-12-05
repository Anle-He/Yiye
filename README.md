# 一页 Yiye

一页是一款 Windows 应用，用来记录读过的书、看过的影视作品。

## 安装

从 [GitHub 下载安装包](https://github.com/Anle-He/Yiye/releases/latest)，运行文件名以 `Yiye-Setup` 开头的安装程序。需要 Windows x64 及 [.NET 10 Desktop Runtime](https://dotnet.microsoft.com/download/dotnet/10.0)。

## 开始记录

- 点「添加作品」，选书籍或影视，填个标题就能保存。
- 读完或看完后，打开作品记下日期、感想及评分。重读或重看时，在原来的作品页再记一次。
- 读到一半有想法，可以先写在「思绪」里。每部作品的思绪可以导出为 Markdown。

回看时，点首页封面即可打开最近完成的作品，也可以去作品库搜索或按月浏览。[使用说明](docs/INTERACTION.md)

记录及封面保存在本机，默认目录是 `%LOCALAPPDATA%\Yiye`。

## 从源码构建

参见[构建步骤](docs/RELEASE.md#本地构建)。用当前源码生成的安装包安装后，还可[在 Codex 中查询记录](docs/INTERACTION.md#在-codex-中查询)。
