# Working on Yiye

Yiye is a personal, local-first Windows journal for books, films, and series. Prioritize local use and updates. Keep accounts, cloud sync, telemetry, social features, recommendations, and online dependencies out unless explicitly requested.

## Scope

- Set the working directory explicitly to the active checkout root. Check `git status` before and after editing. Preserve unrelated changes and keep machine-specific paths out of tracked files.
- Limit edits to the task. Push, open or merge pull requests, create tags, or publish releases only when the user explicitly requests that action in the current conversation.

## Protect the library

- Resolve `records.db` and `covers/` through [DataPaths](src/Yiye.Core/Data/DataPaths.cs). Account for environment overrides and legacy libraries. Keep live data out of the checkout, build output, and installation.
- Use temporary libraries for tests. Before an [isolated run](README.md#试用源码版) with `YIYE_DATA_DIR`, confirm the desktop app is closed. A second launch activates the running instance.
- Back up affected data before migrations or destructive operations. Verify migrations on a copy of the existing library, including covers.

## Verification

- Run `dotnet test .\Yiye.slnx -c Release --filter "Category!=Manual&Category!=LocalData"`.
- For UI changes, also run the [WPF smoke test](docs/ARCHITECTURE.md#验证). It covers layout, navigation, and detail-page rating typography.
- Report smoke tests and desktop inspection separately. State what ran and the exact error or limitation for any blocked check.

## Local updates

1. Follow the [build steps](docs/RELEASE.md#本地构建). Use `scripts\build-installer.ps1` for `win-x64` with `SelfContained=false` and `PublishSingleFile=false`. Check that the target has the .NET 10 Desktop Runtime.
2. Resolve the install directory from the environment or user instructions. Confirm all desktop instances are closed before updating. Inno Setup must deploy the full `artifacts\win-x64` tree, including desktop binaries, manifests, dependencies, and [versioned MCP files](docs/ARCHITECTURE.md#mcp-启动).
3. Compare installed files with the publish output. Launch the installed `Yiye.App.exe` and verify it stays responsive and shows the existing library on the dashboard. Leave Smart App Control unchanged and report its observed state. If startup is unclear, check the Code Integrity log for new Yiye blocks.

Revisit signing, packaging, runtime inclusion, and update delivery before a public release.
