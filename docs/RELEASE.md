# 发布流程

正式发布只从版本标签对应的提交构建。项目版本统一定义在根目录的 `Directory.Build.props`，应用项目、安装脚本和安装程序不得各自维护默认版本。

## 本地构建

在装有 .NET 10 SDK 的 Windows 上，从仓库根目录运行：

```powershell
dotnet restore .\Yiye.slnx --locked-mode
dotnet build .\Yiye.slnx --no-restore -c Release
```

需要生成安装包时，安装 Inno Setup 6.7.3，再运行 `.\scripts\build-installer.ps1`。安装包在 `artifacts\installer`，完整的多文件发布目录是 `artifacts\win-x64`。

本机覆盖安装前关闭一页，安装时选择现有安装目录。验收时逐项核对安装文件与发布目录，启动该目录中的一页并确认能读取现有作品和封面。直接验证数据库迁移时使用资料库副本。 [数据目录与迁移](ARCHITECTURE.md#存储与查询)

项目结构及资料库存放位置见[技术架构](ARCHITECTURE.md)。

## 发布前

在原始电脑上完成以下检查：

1. 更新 `VersionPrefix`、`AssemblyVersion` 和 `FileVersion`；需要预发布标识时再在 `Directory.Build.props` 中定义 `VersionSuffix`，并提交依赖锁文件。
2. 从候选提交执行 Release 构建、自动测试和手动界面检查。
3. 验证安装、启动、升级、卸载和现有数据库迁移。
4. 确认工作区干净，候选提交已经合并到 `main`。

## 构建发布产物

正式打标签前，可以从 GitHub Actions 手动运行 `Release artifacts` 工作流。它会从所选分支生成候选 ZIP 和安装包，用于验证完整发布路径，但不会创建标签或 Release。

从已验收的提交创建与项目版本一致的标签：

```powershell
$version = (dotnet msbuild .\src\Yiye.App\Yiye.App.csproj -nologo -getProperty:Version).Trim()
git tag -a "v$version" -m "Yiye $version"
if ($LASTEXITCODE -eq 0) { git push origin "refs/tags/v$version" }
```

标签会触发 `Release artifacts` 工作流。工作流固定 .NET SDK 10.0.400 和 Inno Setup 6.7.3，校验安装程序下载、还原锁定依赖、检查 framework-dependent 发布目录的必要文件，并重新执行构建和自动测试，然后生成：

- `Yiye-<版本>-win-x64.zip`
- `Yiye-Setup-<版本>.exe`

等标签对应的工作流通过后，从 Actions 下载产物，或在本机从同一提交运行 `.\scripts\build-installer.ps1` 生成安装包，再将 `artifacts/win-x64` 的内容压缩为上述 ZIP。使用待发布的安装包进行覆盖安装验收，检查原有作品、封面和思绪。记录该安装包的 SHA-256，手动创建 GitHub Release 并上传对应的 ZIP 和已验收的安装包。

如果标签与 `Directory.Build.props` 中的版本不一致，工作流会直接失败。不要通过修改工作流产物或重新使用旧标签绕过该检查。
