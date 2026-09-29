# UnityJanitor

Unity 工程磁盘维护工具（Windows）：Avalonia GUI + 面向 AI agent 的 `ujanitor` CLI。整合并逐步取代以下工具：

| 模块 | 来源 | 阶段 |
|---|---|---|
| Library 清理 | Remove-UnityLibraries.ps1 | 阶段一 ✅ |
| GUID 重复扫描 | MetaDuplicateGuidScanner | 阶段二 ✅ |
| 工程对比 | UnityProjectDiff | 阶段二 ✅ |
| 重复文件 → 硬链接 | DupeToHardLink | 阶段三 ✅ |
| 打包目录扫描 / 归档压缩 | 新增 | ✅ |
| CLI（ujanitor）+ Skill | 新增 | ✅ |

## 结构

- `UnityJanitor.Core` — 各功能引擎，无 UI 依赖，可独立测试
- `UnityJanitor.App` — Avalonia 11 GUI（CommunityToolkit.Mvvm），界面中文
- `UnityJanitor.Cli` — `ujanitor` CLI（net8.0 / NativeAOT），面向 AI agent，输出英文
- `Skill/` — SKILL.md 与参考文档源，发布时组装为 `ujanitor_skill/`
- `UnityJanitor.Tests` — xUnit 测试（Core + Cli + Skill 契约漂移闸门）

## 构建与运行

```
dotnet build UnityJanitor.sln
dotnet run --project UnityJanitor.App     # GUI
dotnet run --project UnityJanitor.Cli -- --help   # CLI（需网络还原时改跑 bin 下已构建 exe）
dotnet test
```

## ujanitor CLI

为 AI agent 设计的命令行前端（人类也能用）：stdout 单数据流 / stderr 进度 / 语义化退出码，
`--json` 输出单文档契约，破坏性操作必须 `--execute` 显式开启（不带即预览）。

```
ujanitor lib scan <root>              # 盘点 Unity 工程可清理缓存
ujanitor lib clean <proj...> --execute
ujanitor build <root>                 # 扫描打包目录（删除建议印在输出里，交给 shell）
ujanitor guid <project>               # GUID 重复扫描
ujanitor diff <projA> <projB>         # 工程对比
ujanitor dup scan <root> [--min-size 1MB]
ujanitor dup link <root> --execute    # 重复文件 → NTFS 硬链接
ujanitor archive <proj...> -o <dir>   # 归档 zip（非破坏）
ujanitor patch <old> <new> -o <out>   # 打差分包（新增/修改文件 → zip，非破坏）
```

### 安装 Skill（给 AI agent）

运行 `Publish.ps1` 后，`Publish/<版本>/win-x64/ujanitor_skill/` 即完整 skill 包
（`SKILL.md` + `references/` + `bin/ujanitor.exe`），把该目录装进 agent 的 skill 体系即可；
agent 也可以直接把 `bin` 加入 PATH 使用。

## 发布

```
.\Publish.ps1            # 版本号取 Directory.Build.props，或 -Version x.y.z
```

发布前强制跑全量测试（含 Skill ↔ CLI 契约一致性检查），产物：GUI 单文件 exe +
`ujanitor.exe`（NativeAOT）+ 组装好的 `ujanitor_skill/`，输出到版本目录与 `Publish/Latest`。

版本控制使用 git（GitHub 私有仓库 `Barbarbarbarian/UnityJanitor`）；构建产物由 `.gitignore` 排除。
