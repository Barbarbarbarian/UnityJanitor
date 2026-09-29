# ujanitor output reference

Field dictionary and JSON shapes per command. The JSON contract is camelCase,
enums serialize as strings, and it only grows additively (fields are added,
never renamed or repurposed). With `--json`, stdout contains exactly one JSON
document — success shapes below on exit code 0, or
`{"message": "...", "hint": "..."}` on nonzero exit codes.

## find

Discovery only — no handoff suggestions in the output; orchestration (which
project goes to `lib clean` / `archive` next) is yours as the agent.

Text: one line per project, sorted by path.

```
2 Unity project(s) under D:\Games (depth 4):
D:\Games\P1  Unity 2022.3.10f1  Library 12.3 GB  svn  last asset write 2026-09-01 13:22
D:\Games\P2  Unity 6000.0.2f1  no Library yet  No VCS  last asset write unknown
```

JSON: `{ "roots": [...], "depth": 4, "librarySizes": false, "projects": [DiscoveredProject...] }`

DiscoveredProject fields:

- `projectPath` — absolute path of the project root
- `unityVersion` — from `ProjectSettings/ProjectVersion.txt`, null when unreadable or absent
- `hasLibrary`, `hasSvn`, `hasGit` — booleans; VCS flags walk parent folders
  (SVN 1.7+ and Git keep metadata only at the working-copy root)
- `librarySizeBytes` — null unless `--library-sizes` was passed
- `assetsLastWriteTime` — mtime of the Assets folder (activity signal)

System folders (`Windows`, `Program Files`, `ProgramData`, `$RECYCLE.BIN`, …)
are pruned during traversal; explicit roots are never pruned. Folders with a
`package.json` (Unity editor templates) are skipped.

## lib scan

Text: one line per project, then nothing else.

```
2 Unity project(s) under D:\Games (depth 3), 41.2 GB reclaimable:
D:\Games\P1  Library 12.3 GB + extras 1.2 GB = 13.5 GB  (last write 2026-09-01 13:22)
```

JSON: `{ "root": "...", "depth": 3, "projects": [ProjectCleanEntry...] }`

ProjectCleanEntry fields:

- `projectPath`, `libraryPath` — absolute paths
- `librarySizeBytes`, `totalSizeBytes` — sizes in bytes
- `extraFolders` — `[{ "kind": "temp|logs|obj|userSettings", "path": "...", "sizeBytes": n }]`
- `lastWriteTime` — project folder mtime

## lib clean

Preview (no `--execute`): `{"executed": false, "recycleBin": false, "preview": [ProjectCleanEntry...], "results": null}`
Executed: `{"executed": true, "recycleBin": false, "preview": null, "results": [EntryDeleteResult...]}`

EntryDeleteResult: `projectPath`, `success`, `freedBytes`, `error` (null on success).
Per-project failure sets exit code 3; other projects still executed.

## build

JSON: `{ "root": "...", "depth": 3, "builds": [UnityBuildEntry...] }`

UnityBuildEntry: `buildPath` (the whole folder), `exePath`, `productName`,
`unityVersion` (nullable), `sizeBytes`, `lastWriteTime`.
Text mode appends the removal handoff line `  -> to remove: rm -rf "<buildPath>"`
per entry — text only, not part of the JSON shape.

## guid

JSON: array of groups.

```
[{ "guid": "1111...", "status": "identical|different|missingFile|folder",
   "assets": [{ "assetPath": "...", "metaPath": "...", "isFolder": false,
                "exists": true, "sizeBytes": 10, "contentHash": "AB12..." }] }]
```

`contentHash` is only set when content was actually hashed (size mismatch
short-circuits to `different`). Groups are ordered most dangerous first:
different → missingFile → folder → identical.

## diff

JSON: `{ "entries": [ProjectDiffEntry...], "guidsCompared": n, "identicalCount": n }`

ProjectDiffEntry: `status` (`onlyInA|onlyInB|moved|changed`), `guid`,
`relativePathsA`, `relativePathsB` (zip `/`-style relative paths),
`contentEqual` (true/false, null when not compared), `sizeA`, `sizeB`.

## dup scan

JSON: `{ "groups": [...], "filesScanned": n, "savableBytes": n, "alreadyLinkedFiles": n }`

Group: `{ "hash": "<md5 hex uppercase>", "fileSize": n, "paths": [...],
"alreadyLinkedCount": n }` — paths sorted (keeper is `paths[0]`), savable =
`(paths.length - alreadyLinkedCount - 1) * fileSize`.

## dup link

Preview: `{ "scan": DuplicateScanResult, "results": null }`
Executed: `{ "scan": ..., "results": [HardLinkResult...] }`

HardLinkResult: `filePath`, `keeperPath`, `success`, `freedBytes`, `error`,
`alreadyLinked` (true = was already linked, zero-byte no-op). Re-running
`dup link --execute` is safe: existing links are skipped and reported as
`alreadyLinked`.

## archive

JSON: `{ "singleArchive": false, "archives": [ArchiveResult...] }`

ArchiveResult: `archivePath` (timestamped zip name, never overwrites),
`fileCount`, `originalBytes`, `archiveBytes`, `elapsed` (hh:mm:ss).

## patch

`patch <old> <new>` compares two folders file-by-file (typical pair: two Unity
build outputs) and packages the added/changed files into a zip that keeps
their relative paths — unzip it over the old folder to apply the increment.
`diff` compares Unity projects by asset GUID; `patch` compares raw folders by
file path.

Preview (`--preview`): `{"preview": true, "analysis": ..., "result": null}`
Executed: `{"preview": false, "analysis": null, "result": ...}`

PatchAnalysis fields:

- `oldRoot`, `newRoot` — absolute paths
- `changed` — [PatchFileEntry...] to be packaged: `relativePath` ('/'-style,
  equals the zip entry name), `sizeBytes`, `status` (`added|changed`)
- `removedFiles` — paths that exist only in the old folder. Unzipping the
  patch cannot delete them; they linger in the patched folder.
- `newFilesScanned` — total files under the new folder
- `identicalCount` — same path + same content, skipped

PatchResult adds: `archivePath` (null when nothing differed — no zip written),
`packaged` (files actually in the zip), `failedFiles`
(`[{ "relativePath", "error" }]` — unreadable files skipped; any entry means
the zip is incomplete, exit code 3), `patchBytes`, `archiveBytes`, `elapsed`.

## Exit code 3 detail

For batch actions (`lib clean --execute`, `dup link --execute`) partial
failure exits 3 with every item's own `[ok]`/`[FAIL] reason` line in text
mode, or `success: false` items in JSON.
