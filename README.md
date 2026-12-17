# UnityJanitor

Unity 工程磁盘维护工具（Windows）。包含扫描 Unity 项目、扫描打包后程序、批量删除 Library 目录、使用硬链接去重等功能。可能能够帮你省下几十 GB 的磁盘空间（已经帮作者省下了）。

项目包含基于 Avalonia 的图形界面，以及面向 AI agent 的 `ujanitor` CLI。

本项目原为团队内部工具，每项功能均产生于团队的实际需要，现取得授权公开发布。

![主界面：工程发现](Docs/screenshot-main.png)

## 功能

| 功能 | 说明 |用途示例|
|---|---|---|
| 工程发现 | 盘点目录树里的所有 Unity 工程，含从未打开过、没有 Library 的；读出编辑器版本、版本控制状态与 Assets 最近写入时间，勾选后带入其他功能页 | 找到忘记位置、埋得很深的或忘记其存在的 Unity 项目，交给后续流程处理|
| Library 清理 | 扫描各工程的 Library 及可选缓存目录（Temp / Logs / obj / UserSettings），按可释放大小排序，勾选删除（回收站或永久） | 删除不常打开但又希望保留在磁盘上的 Unity 项目里的 Library 目录，来释放磁盘空间。|
| 打包目录扫描 | 识别 exe + 同名 `_Data` 的打包产物，读出 Unity 版本与体积，支持整目录删除 | 找到忘记位置、埋得很深的或忘记其存在的 Unity 打包后程序。|
| GUID 重复扫描 | 扫描 `.meta` 的 GUID 重复，按内容一致 / 内容不一致 / 文件缺失 / 文件夹分组呈现 | 合并两个或多个 Unity 项目时，防止文件冲突。|
| 工程对比 | 按 GUID 对比两个工程的资源：仅 A 有 / 仅 B 有 / 移动过 / 内容改过 | 合并两个或多个 Unity 项目时，解决文件不一致问题。|
| 重复文件 → 硬链接 | 大小 → MD5 两阶段找出重复文件，同盘 NTFS 硬链接替换以释放空间（先移 `.bak` 再建链，失败自动还原） | 一个文件内容存放在多个目录下时，使用硬链接去重来减少磁盘空间占用。|
| 归档压缩 | 工程压成 zip（排除清单自动合并版本控制忽略规则，junction 链接物化进包），支持全部工程单包或每工程一包 | 备份一个或多个项目，但不想在压缩归档时手动排除 Library 等无关项目。|
| 差分包 | 对比新旧两个目录，把新增与有变化的文件打成增量 zip，解压覆盖旧目录即完成更新 | Unity 程序重新打包后，需要在远程计算机更新为新版本时，可制作并传输差分包，来避免在低带宽网络传输完整程序。|

以上功能均有对应的 `ujanitor` 子命令，可脚本化使用（见下文）。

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

CI 自动发版：推送 `v*` 标签触发 [release.yml](.github/workflows/release.yml)——同一测试闸门，
产物为两个 zip（`UnityJanitor-<v>-win-x64.zip` GUI 单文件、`ujanitor_skill-<v>-win-x64.zip`
skill 包），直接创建 GitHub Release。Actions 页也可手动触发，产出**草稿** Release 供预检。

版本控制使用 git（GitHub 仓库 `Barbarbarbarian/UnityJanitor`），基于 MIT 协议开源；构建产物由 `.gitignore` 排除。

## 许可证

本项目基于 [MIT](LICENSE) 协议发布，版权所有 © 2026 cyberMaestro。
