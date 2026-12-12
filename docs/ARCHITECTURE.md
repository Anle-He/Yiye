# 技术架构

## 项目职责

| 项目 | 职责 |
| --- | --- |
| `Yiye.App` | .NET 10 WPF 应用，负责页面、操作编排、本地封面文件管理和思绪导出 |
| `Yiye.Core` | 数据模型、评分与日期规则、SQLite 查询、迁移和备份 |
| `Yiye.Mcp` | 本机查询服务器，负责查询权限、会话生命周期和 MCP 请求结果 |
| `Yiye.Tests` | 使用合成数据库验证业务行为，单独运行 WPF 窗口冒烟测试 |

## 页面与视觉约定

`App` 负责单实例激活和依赖初始化，`MainWindow` 负责公共顶栏及页面导航。各页面通过事件请求打开作品或编辑记录。`LibraryApplication` 串行执行作品、完成记录和思绪写入，并用 `WorkChange` 把受影响的作品摘要交还给页面。异步详情刷新使用导航版本，离开页面后丢弃旧结果。

公共色彩、表单和作品卡片模板在 `Themes/ApplicationTheme.xaml`，图标及刻度轮样式有独立资源。用陶土色突显主要操作，暖灰背景和浅色面板给封面和作品标题留出对比度。焦点样式须支持键盘定位，鼠标操作后的页面应保持清楚。

首页和作品库通过 `ShelfCoverLoading` 在后台加载封面，共用解码缓存。首页空闲时预加载作品库首屏，最多 16 张、16 MiB。作品库首次显示后释放预加载时保留的引用。替换封面后按最新路径更新，不应改变封面槽位尺寸。首页的三列榜单标题和首行起点保持对齐。`AuthorShelfPanel` 在空间不足时优先保留靠前的书脊，悬停和焦点位移动画需预留顶部空间。`CoverMotion` 衔接月份、列表与详情之间的封面过渡，遵循系统动画设置。

`WorkDetailView` 把资料与记录放在同一面板，评分环按 `RatingScale.RankMaximum` 归一化。`ReadingCompletionPopover` 处理新阅读的日期和评分。观看、编辑与历史补记沿用独立窗口，显示相关历史进度和已有笔记。

## 存储与查询

默认数据目录为 `%LOCALAPPDATA%\Yiye`，数据库为 `records.db`，封面位于 `covers/`。可用 `YIYE_DATA_DIR` 指定数据目录。旧安装仍可通过 `QUIETSHELF_DATA_DIR` 或旧默认资料库读取原数据。源码、发布目录与用户资料分开存放。

- `WorkRepository` 负责作品元数据和摘要，`ExperienceRepository` 负责体验和历史进度。体验写入与状态刷新在同一事务，状态派生共用 `WorkStatusSql`。
- `TagRepository` 管理标签与作品的关联。`tags` 在同一类别内按规范化名称去重，`work_tags` 用复合外键保证标签与作品类别一致。作品改类时，`WorkRepository` 在同一事务里解除原关联、更新类别并在新类别下复用或新建同名标签。
- `ThoughtsRepository` 负责缘起与随记，随记及思绪更新时间在同一事务提交。桌面读全量思绪，MCP 分页由 `McpLibraryQueries` 处理。
- `DashboardQueries` 为首页和 MCP 提供同一份作者排行查询。作品库由 `LibrarySelection` 按类别和标签筛选，`WorkTagStanding` 在关键词搜索和分页前计算[标签内分档](PRODUCT.md#阅读与观看)。
- `CoverRepository` 负责导入、重排、文件暂存和失败恢复。删除作品与封面写入使用相同的目录锁。封面处理规则见[封面导入说明](INTERACTION.md#封面)。

`DatabaseMigrator` 按 `PRAGMA user_version` 执行迁移。`DatabaseBackup` 校验迁移前副本。第 5 版新增标签和作品关联表。历史 `media_entries` 是支持旧资料库升级的输入。升级启用 WAL，同版本重新打开时保留现有 journal mode。

## MCP 启动

安装目录中的 `mcp/launch-mcp.cmd` 根据 `mcp/current.txt` 启动对应版本。安装程序先放完整新版本再更新指向，运行中的查询会话保留原目录，后续安装可回收已闲置的旧版本。

MCP 使用独立的只读数据库连接，SQL 负责筛选和分页，查询会多取一条以判断是否还有下一页。`list_tags` 返回标签、关联作品数和已评分作品均分，`search_works` 的 `tag` 参数按规范化名称精确匹配。服务器的授权和运行时约束与桌面设置一致。 [配置与授权步骤](INTERACTION.md#在-codex-中查询)

## 思绪导出

`ThoughtsOkfExporter` 生成单作品、自包含的 OKF 0.2 Markdown。YAML 文件头包含 `type: Reading`、标题、作品名、已填写的书籍作者及 `yiye_work_id`。正文保留缘起与随记内容，随记按日期排列，稳定的 `yiye_thought_id` 保存在 HTML 注释中。

导出先完整写入目标目录中的临时文件，再移动替换目标。失败时清理临时文件并保留此前的目标内容。

## 验证

常规测试覆盖主要仓储、评分与状态、封面文件恢复、兼容迁移、思绪导出和 MCP 权限及生命周期。

```powershell
dotnet test .\Yiye.slnx -c Release --filter "Category!=Manual&Category!=LocalData"
dotnet test .\Yiye.slnx -c Release --no-build --filter "Category=Manual"
```

常规测试保持无头。手动冒烟在独立进程中运行单一 WPF `Application`，检查常用操作、焦点恢复、不出界、不重叠和滚动可达。可用 `YIYE_UI_SNAPSHOT_DIR` 输出截图检查字号、留白、截断和其他样式。需要真实资料时使用临时库副本。
