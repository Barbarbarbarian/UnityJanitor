# UnityJanitor

Unity 工程磁盘维护工具（Avalonia GUI），整合并逐步取代以下工具：

| 模块 | 来源 | 阶段 |
|---|---|---|
| Library 清理 | Remove-UnityLibraries.ps1 | 阶段一 ✅ |
| GUID 重复扫描 | MetaDuplicateGuidScanner | 阶段二 |
| 工程对比 | UnityProjectDiff | 阶段二 |
| 重复文件 → 硬链接 | DupeToHardLink | 阶段三 |

## 结构

- `UnityJanitor.Core` — 各功能引擎，无 UI 依赖，可独立测试
- `UnityJanitor.App` — Avalonia 11 GUI（CommunityToolkit.Mvvm）
- `UnityJanitor.Tests` — xUnit 测试

## 构建与运行

```
dotnet build UnityJanitor.sln
dotnet run --project UnityJanitor.App
dotnet test
```

版本控制使用 SVN（不使用 git）。首次提交前请将 `bin`、`obj` 加入 svn:ignore。
