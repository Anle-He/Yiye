# 技术架构

## 项目职责

| 项目 | 职责 |
| --- | --- |
| `Yiye.App` | .NET 10 WPF 应用，负责页面、操作编排、本地封面文件管理和思绪导出 |
| `Yiye.Core` | 数据模型、评分与日期规则、SQLite 查询、迁移和备份 |
| `Yiye.Mcp` | 本机查询服务器，负责查询权限、会话生命周期和 MCP 请求结果 |
| `Yiye.Tests` | 使用合成数据库验证业务行为，单独运行 WPF 窗口冒烟测试 |

## 页面和操作

`App` 处理单实例激活，创建本地数据库和主窗口。`MainWindow.xaml.cs` 连接页面事件，处理全局快捷键、窗口生命周期和忙碌状态。`Shell/` 下的分部类负责导航、目录刷新、作品操作和思绪编辑。下列状态和规则可以脱离窗口单独测试。

| 组件 | 负责的决定 |
| --- | --- |
| `LibraryNavigation` | 从哪里进入作品、返回哪个页面、恢复哪一段滚动位置。每次切页更新版本，迟到的加载结果不能覆盖新页面。 |
| `WorkCatalog` | 维护按最近活动排列的作品摘要。增量更新沿用数据库的日期、创建时间和 ID 顺序，补记或删除后与重新打开资料库一致。 |
| `LibrarySelection`、`WorkTagStanding` | 先按书影类别和标签确定范围，再计算单标签档位，最后应用关键词和排序。关键词、翻页不改变同组名次。 |
| `ShelfPagination` | 保留筛选或月份视图给出的作品顺序，按网格能容纳的行数和列数分页。窗口缩放时尽量让原页第一部作品留在当前页。 |
| `DashboardOverview` | 根据已完成的作品生成计数、最近六部和各类高分前三。首页隐藏时延后刷新统计，返回时合并更新。换封面只更新对应卡片。 |

`LibraryApplication` 串行执行作品、完成记录、标签、主封面和思绪的写入。`WorkChange` 指明受影响的作品和变更类型。只改标签时刷新标签和作品列表，保留详情页中已展开的记录。随记写入失败时可带着原草稿重试。若写入成功后页面刷新失败，应用会提示已保存，避免重复提交。

## 界面和主题

`Themes/Palette.xaml` 定义色彩、字体和封面底纹，`ApplicationTheme.xaml` 组合公共控件、标题、文本框和表单样式。`Shell.xaml`、`Dashboard.xaml`、`Shelf.xaml` 分别由主窗口、首页和作品库加载。图标及刻度轮有各自的资源字典。顶栏、搜索和筛选以陶土色表示当前选择，书籍和影视用不同图标辅助区分。`PageLayout` 依据工具栏下方的实际空间切换首页与详情的紧凑布局。

`LibraryShelfPanel` 最多保留一页卡片。筛选或排序时先按作品 ID 或月份匹配原卡片，再复用空出的卡片。隐藏的卡片不参与布局和键盘导航，更新作品目录时清除。每张月份卡片最多展示三张封面，切换类别时复用原有的预览控件。

完成记录、思绪列表和随记共用 `ReadingList` 样式，按可视范围创建和回收列表项，按像素滚动。

首页、作品库和思绪通过 `ShelfCoverLoading` 异步加载封面并共用解码缓存。首页空闲时预加载作品库首屏，最多 16 张、16 MiB，首次显示后释放预加载引用。多页作品库和月份总览在切换类别时临时保留被替换的缩略图，最多 16 MiB，离开作品库、切换视图或更新目录时释放。

`CoverText` 只处理缺封面时显示的标题，末尾两个字保持在一起，搜索、朗读和存储仍使用原文。`CoverMotion` 衔接月份、列表与详情之间的封面过渡，遵循系统动画设置。`AuthorShelfPanel` 在空间不足时优先展示靠前的书脊，预留焦点和悬停上移的空间。

`WorkDetailView` 的评分环按 `RatingScale.RankMaximum` 归一化。评分项名称单独使用 `ExperienceDimensionFont`，依次回退到 Monotype Corsiva、Gabriola 和 Palatino Linotype。常规字号 19，前三个字母 26，分项数值使用 Georgia 22 和 14。作品综合分和本次评分使用 Georgia 25 和 30。`ReadingCompletionPopover` 处理新阅读的日期和评分，观看、编辑与历史补记沿用独立窗口。

### 设计参考

- [PowerToys 设置导航服务](https://github.com/microsoft/PowerToys/blob/main/src/settings-ui/Settings.UI/Services/NavigationService.cs) 集中处理切页和返回。一页把返回关系保存在 `LibraryNavigation`，动画与焦点交给 WPF 页面处理。
- [Playnite 桌面模式](https://api.playnite.link/docs/manual/gettingStarted/playniteDesktopMode.html) 区分顶栏、筛选区和作品网格。一页将类别、标签和排序与封面或月份视图分组，窄窗口下允许标签独立滚动。
- [MaterialDesignInXamlToolkit 的资源字典说明](https://github.com/MaterialDesignInXAML/MaterialDesignInXamlToolkit/wiki/FAQ) 展示了按控件加载样式的方式。一页在应用级共享基础资源，在对应页面加载专用模板。

## 存储与查询

默认数据目录为 `%LOCALAPPDATA%\Yiye`，数据库为 `records.db`，封面位于 `covers/`。可用 `YIYE_DATA_DIR` 指定数据目录。旧安装仍可通过 `QUIETSHELF_DATA_DIR` 或旧默认资料库读取原数据。源码、发布目录与用户资料分开存放。

- `WorkRepository` 负责作品元数据和摘要，`ExperienceRepository` 负责体验和历史进度。体验写入与状态刷新在同一事务，状态派生共用 `WorkStatusSql`。
- `TagRepository` 按类别和规范化全名去重。`parent_id` 指向同类一级标签，`sort_order` 决定同级顺序。`work_tags` 只保存直接关联，用复合外键保证类别一致。作品改类时，`WorkRepository` 在同一事务里解除原关联、更新类别并在新类别下复用或新建同名标签。
- `WorkTag.Matches` 和 `WorkSummarySql.TagMemberships` 都将二级标签关联计入上级，每部作品在同一组只计一次。`WorkSummarySql.TagOrder` 统一详情、标签列表和 MCP 的顺序。
- `ThoughtsRepository` 负责缘起与随记，随记及思绪更新时间在同一事务提交。桌面与 MCP 共用最近一则随记的选取规则，按记录日期、创建时间、ID 依次判定。桌面按时间正序读取全文，MCP 按时间倒序分页。
- `DashboardQueries` 为首页和 MCP 提供同一份作者排行查询。`WorkSummarySql` 以十分之一分为整数单位汇总评分，作品展示均分和标签均分在整数域内取整。作者分使用各作品未取整的均分。[标签内分档规则](PRODUCT.md#阅读与观看)只应用于作品库单标签封面视图。
- `CoverRepository` 负责导入、重排、文件暂存和失败恢复。删除作品与封面写入使用相同的目录锁。若删除中断后作品仍在、原目录缺失，启动时会还原唯一匹配的暂存目录，冲突时保留现场。封面处理规则见[封面导入说明](INTERACTION.md#封面)。

`DatabaseMigrator` 按 `PRAGMA user_version` 执行迁移。`DatabaseBackup` 校验迁移前副本，重试时保留首份有效备份，另存本次起始版本的快照。历史 `media_entries` 是支持旧资料库升级的输入。升级启用 WAL，同版本重新打开时保留现有 journal mode。

第 5 版新增标签和作品关联表，第 6 版在 `tags.seal` 保存印样编号。第 7 版识别形如 `一级/二级` 的旧名称，按类别补齐上级，保留原标签 ID、印样和作品关联。首次排序将有下属的分组放在前面，同级按中文名称初始化，此后沿用保存的顺序。

## MCP 启动

安装目录中的 `mcp/launch-mcp.cmd` 根据 `mcp/current.txt` 启动对应版本。安装程序先放完整新版本再更新指向，运行中的查询会话保留原目录，后续安装可回收已闲置的旧版本。

MCP 使用独立的只读数据库连接。概览、作品记录、历史进度和作品思绪的多条查询在同一读事务中完成，保证单次响应使用同一份快照。SQL 负责筛选和分页，查询会多取一条以判断是否还有下一页。`list_tags` 返回标签、关联作品数和已评分作品均分。`search_works` 的 `tag` 参数按规范化全名精确匹配，一级标签包含下属作品。服务器的授权和运行时约束与桌面设置一致。 [配置与授权步骤](INTERACTION.md#在-codex-中查询)

## 思绪导出

`ThoughtsOkfExporter` 生成单作品、自包含的 OKF 0.2 Markdown。YAML 文件头包含 `type: Reading`、标题、作品名、已填写的书籍作者及 `yiye_work_id`。正文保留缘起与随记内容，随记按日期排列，稳定的 `yiye_thought_id` 保存在 HTML 注释中。

导出先完整写入目标目录中的临时文件，再移动替换目标。失败时清理临时文件并保留此前的目标内容。

## 验证

常规测试覆盖导航、作品排序、分页、评分与状态、封面恢复、兼容迁移、思绪导出、桌面与 MCP 查询结果的一致性，以及 MCP 权限及生命周期。

```powershell
dotnet test .\Yiye.slnx -c Release --filter "Category!=Manual&Category!=LocalData"
dotnet test .\Yiye.slnx -c Release --no-build --filter "Category=Manual"
```

常规测试保持无头。手动冒烟在独立进程中运行单一 WPF `Application`，各场景位于 `tests/Yiye.Tests/Ui/`。测试检查操作、焦点恢复、滚动和控件边界，并读取实际渲染的评分项字体、字号和前三个字母的强调样式。可用 `YIYE_UI_SNAPSHOT_DIR` 输出截图检查字号、留白、截断和其他样式。需要真实资料时使用临时库副本。
