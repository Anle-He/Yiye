# 技术方案

## 基础

应用使用 .NET 10 与 WPF，SQLite 保存本地数据。代码集中在一个应用项目中；本机发布使用依赖 .NET Desktop Runtime 的 win-x64 多文件目录。

## 职责与目录

| 位置 | 职责 |
| --- | --- |
| `Models` | 作品、体验、封面、缘起、随记和查询结果中的事实数据；四维评分与日期约束 |
| `Presentation` | 卡片文案、评分档位、日期显示、月份分组和作品库筛选状态 |
| `Views` | 首页、作品库、作品详情、思绪列表与作品思绪；各页面的绑定、布局、焦点和交互事件 |
| `Controls` | 封面堆和封面网格布局 |
| `Operations/LibraryApplication.cs` | 作品、完成记录、缘起与随记的保存、删除，操作结果及详情和首页数据加载 |
| `Data` | 显式 SQL、文件与数据库一致性、连接配置、初始化与迁移 |
| `Export` | 将单部作品的思绪生成并保存为 OKF 0.2 Markdown 文件 |
| `Themes/ApplicationTheme.xaml` | 颜色、字号、间距、表单样式、评分展示和作品卡片模板 |

`App` 负责单实例激活、主题和依赖创建。`MainWindow` 是导航外壳，负责首页、作品库、详情与思绪切换，协调编辑窗口与操作结果。页面通过事件请求打开作品或编辑记录。

## 页面与刷新

`LibraryView` 保存类别、搜索词和展开月份；筛选改变时回到月份概览。`DashboardView` 展示书影统计、评分榜与最近完成的作品。`WorkDetailView` 展示作品、待完成体验、完成记录与封面。

最近完成的 `BalancedTitleBlock` 按当前字体和可用宽度排布两行标题。`TitleLineBalancer` 优先使用完整词语之间的断点，再比较两行宽度；`TitleWordBoundaries` 调用 Windows 自带 ICU 的中文词典分词。所用 `icu.dll` 自 Windows 10 1903 起提供，接口不可用时回退到字符边界排版。分词在本机完成。参见 [Windows ICU 接口](https://learn.microsoft.com/en-us/windows/win32/intl/international-components-for-unicode--icu-)与 [ICU 词边界文档](https://unicode-org.github.io/icu/userguide/boundaryanalysis/)。

`ThoughtsView` 展示实际有缘起或随记的作品，按思绪更新时间排列，并提供选择已有作品与添加作品入口。`WorkThoughtsView` 展示单部作品的缘起和随记，发出编辑、导出及打开作品详情的请求。两类详情页记录进入路径，支持相互打开与返回。

启动时读取作品列表。保存或删除返回 `WorkChange`，包含作品 ID、变更类型和最新作品摘要。主窗口替换或移除该作品，再更新作品库和首页；当前打开的是这部作品时重新加载其详情。封面管理窗口在实际修改后触发刷新。导航使用递增版本，已离开的详情加载结果不会覆盖当前页面。

主窗口记录详情来源，并通过返回按钮和 `Alt+←` 恢复来源页；作品库保存滚动偏移并恢复卡片焦点，首页保留最近完成的选中作品。`CoverMotion` 在临时 Canvas 中移动同一封面的图像，切换导航时清理过渡，遵循系统动画设置。详情和记录表单根据可用尺寸重排；`ScorePresentation` 提供量尺和计算说明文案。

## 保存与查询

`LibraryApplication` 串行执行作品、完成记录和思绪写入。完成记录要求填写完成日期。`ExperienceRules` 验证日期顺序和评分范围；`RatingScale` 统一计算单次 Rank；`ScorePresentation` 统一展示档位。

- `WorkRepository` 保存作品信息并读取作品摘要。
- `ExperienceRepository` 保存体验，在事务内更新派生状态，并提供历史进度读取。
- `ThoughtsRepository` 保存每部作品的可选缘起与多条随记，正文不能为空；随记写入与思绪更新时间更新在同一事务内完成，不改变体验或评分。
- `CoverRepository` 协调封面文件暂存、写入、重排、清理与失败恢复。删除作品时，它暂存封面目录，由作品仓储删除数据库记录后清理文件。
- `DashboardQueries` 提供完成时间线、作品聚合评分和作者评分榜。
- `LibraryRepository` 提供现有仓储调用的组合入口，委托给上述组件。

作品状态通过 `WorkStatusSql` 的同一规则派生：已开始且未完成的体验优先，其次是已完成体验，其余为计划状态。查询与写入刷新共用该规则。综合评分仅纳入已完成且四项评分完整的体验。

## 思绪导出

`ThoughtsOkfExporter.Render` 生成单作品、自包含的 OKF 0.2 Markdown 文档，`ExportAsync` 将其写入用户选择的路径。YAML 文件头使用安全引用的字符串，包含非空 `type: Reading`、标题、书名或名称、已填写的书籍作者以及 `yiye_work_id`。正文保留已有缘起与随记文字，按日期排列；每条随记在 HTML 注释中保存 `yiye_thought_id`。

导出不写入封面绝对路径或数据库位置。写入使用目标目录中的临时文件，完整写入后再移动替换目标；失败时清理临时文件。覆盖确认由保存文件对话框处理，导出不修改数据库，也不自动同步 StoryLand。

## 数据目录与迁移

`DataPaths` 解析数据目录并约束封面路径。构造数据库对象仅解析配置，初始化时才创建目录。`SqliteConnectionFactory` 注册评分函数并启用外键。`DatabaseMigrator` 按 `PRAGMA user_version` 执行现有迁移；`DatabaseBackup` 创建并检查迁移前副本。

默认目录为 `%LOCALAPPDATA%\Yiye`，可用 `YIYE_DATA_DIR` 指定。为兼容已有安装，应用也接受 `QUIETSHELF_DATA_DIR`，并在新目录没有数据库时读取已有的旧库。`works` 保存作品，`experiences` 保存体验，`work_covers` 保存封面索引，`progress_entries` 保存历史进度。旧 `media_entries` 表保留迁移来源。当前 schema 版本为 4，新增 `work_thoughts` 保存作品缘起与思绪更新时间，`thought_notes` 保存随记正文、日期、位置及稳定标识。两张新表都通过作品 ID 关联，删除作品时一并删除；现有数据库升级前先生成并检查备份，再在事务中建立新表并更新版本。

写入使用参数化 SQL，体验写入与状态刷新使用同一事务。封面采用暂存与恢复机制。当前版本数据库启动时保留原有 journal mode；升级时启用 WAL。应用数据与源码、发布目录、安装目录分别存放。

## 验证

自动化覆盖仓储操作、评分、状态、历史记录、思绪保存与查询、OKF 导出和失败清理、文件恢复、迁移和操作结果。窗口检查覆盖首页多种宽度、月份展开与滚动、详情布局、评分下拉框及封面窗口。使用本机数据时验证副本；安装验收另行检查完整发布目录及实际安装程序启动。

自动测试与窗口检查分别启动测试进程，避免 WPF 的单 `Application` 实例限制和窗口测试的连接池清理影响其他测试：

```powershell
dotnet test .\Yiye.slnx -c Release --filter "Category!=Manual&Category!=LocalData"
dotnet test .\Yiye.slnx -c Release --no-build --filter "Category=Manual"
```

## 为什么暂不选其他方案

- WinUI 3 的部署面更复杂，本项目暂时不需要它独有的能力。
- Electron 会显著增加安装体积与运行开销。
- Tauri 体积小，但引入 Rust 与 Web 前端双栈，对这个单平台小工具没有明显收益。
