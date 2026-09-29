# ujanitor deeper workflows

## Surveying what projects exist before deciding anything

```bash
# First step of most disk work: what Unity projects are on these disks at all
ujanitor find "D:\" "E:\" --json

# With Library sizes when the goal is reclaiming space (slower: size walk per project)
ujanitor find "D:\UnityProjects" --library-sizes --out "D:\survey.json"
```

`find` reports every Unity project — including never-opened ones without a
`Library` — with its Unity version, VCS status and last asset write. Use it to
pick targets, then feed the exact project paths to the module commands below.
It prints no follow-up suggestions on purpose: the choice of what to do next
is yours (with the user), not the tool's.

## Freeing disk space across a drive of Unity projects

```bash
# 1. Survey: which projects hold how much reclaimable cache
ujanitor lib scan "D:\UnityProjects"

# 2. Confirm scope with the user, then clean selected projects (permanent)
ujanitor lib clean "D:\UnityProjects\ProjA" "D:\UnityProjects\ProjB" --execute

# 3. Same but recoverable (slower for huge Libraries; fills the recycle bin)
ujanitor lib clean "D:\UnityProjects\ProjA" --execute --recycle-bin
```

`lib clean` derives its targets from project structure (Library + Temp/Logs/
obj/UserSettings) — it can never touch Assets, Packages or ProjectSettings.
Narrow the target set with `--include logs` or `--include none` (Library only).

## Finding and reclaiming duplicate content

```bash
# Always filter by size on big trees; the tool refuses whole-drive scans without it
ujanitor dup scan "D:\AssetsLibrary" --min-size 10MB --out "D:\dup-report.json"

# Review groups (keeper = alphabetically first path), then with user consent:
ujanitor dup link "D:\AssetsLibrary" --min-size 10MB --execute
```

The link protocol per file: identity check (already-linked is a no-op) → move
original to `<file>.bak` → create the NTFS hardlink → verify → delete the
`.bak`; on failure it restores the original, and if even the restore fails the
`.bak` is left in place and the error message says where it is. Re-running is
idempotent. `.svn`, `.git`, `Library` and friends are excluded by default —
never add version-control internals to `--exclude`'s opposite (there is no
opt-in for them, by design).

## Comparing two checkouts of a project

```bash
ujanitor diff "D:\Work\MyGame" "E:\Archive\MyGame-2026-06" --json
```

Read the four statuses as: `onlyInA/onlyInB` = added or removed assets,
`moved` = same GUID lives at a different path (renamed/moved in one side),
`changed` = same path, different content (check `contentEqual` on `moved`
entries to see whether a move also modified the file).

## Duplicate GUID triage inside one project

```bash
ujanitor guid "D:\Work\MyGame"
```

- `different` — two assets share a GUID but differ in content: Unity will
  randomly drop one; resolve before opening the project in the Editor.
- `missingFile` — a `.meta` remains but its asset is gone: safe to delete the
  stray `.meta` (with user confirmation).
- `folder` — duplicated folder GUID, usually from a bad copy of a package.
- `identical` — harmless copies of the same content (good hardlink targets,
  see `dup link`).

## Archiving before cleanup or handoff

```bash
# One zip per project (default): Library and caches excluded automatically
ujanitor archive "D:\Work\ProjA" -o "E:\Handoff"

# Everything under one root into one zip, keeping loose files too
ujanitor archive "D:\Work\ProjA" "D:\Work\ProjB" -o "E:\Handoff" --single

# Version-control ignore rules (svn:ignore / .gitignore whole names) are
# merged into the exclude set automatically; add more with --exclude
ujanitor archive "D:\Work\ProjA" -o "E:\Handoff" --exclude "Screenshots"
```

Hardlinks and junctions inside the project are materialized into real content
in the zip, so the recipient gets a self-contained project. Zip names carry a
timestamp (`ProjA_20260922_1930.zip`); re-running never overwrites.

## Shipping an incremental update between two builds

```bash
# Find the build folders first (exe + _Data pairs, with sizes and versions)
ujanitor build "D:\Builds"

# See the diff plan before writing anything
ujanitor patch "D:\Builds\MyGame_v1" "D:\Builds\MyGame_v2" --preview

# Auto-named zip in a directory (timestamped, never overwrites)
ujanitor patch "D:\Builds\MyGame_v1" "D:\Builds\MyGame_v2" -o "E:\Patches"

# Exact zip name (refuses to overwrite unless --overwrite)
ujanitor patch "D:\Builds\MyGame_v1" "D:\Builds\MyGame_v2" -o "E:\Patches\MyGame_v2_patch.zip"
```

Unzip the result over the old build folder — every entry keeps its relative
path, so added/changed files land where they belong. Check `removedFiles` in
the output: files that exist only in the old build survive the overlay, so
plan their deletion separately if they matter. Comparison is size-first
(different size = changed, no read), then file-id (a hardlinked pair is
instantly identical), then a byte-by-byte compare that stops at the first
difference — same-size changes are still caught.
