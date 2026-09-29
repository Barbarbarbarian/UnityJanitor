---
name: unity-janitor
description: Analyze and maintain Unity project disk usage via the ujanitor CLI. Use when users mention finding, listing or surveying Unity projects on disk, Unity Library cleanup, reclaiming Unity disk space, Unity build output folders, incremental patch or diff packages between two build folders, duplicate GUID conflicts, comparing two Unity projects, duplicate files or hardlink conversion, or archiving Unity projects. Read-only analysis commands run freely; destructive steps (--execute) and shell deletions require explicit user confirmation first. Not for non-Unity disk cleanup.
allowed-tools: Bash(ujanitor *), Read, Glob
---

# Unity Janitor CLI Skill

Maintain Unity project disk space with the `ujanitor` CLI: analyze caches, clean
Library folders, scan build outputs, detect duplicate GUIDs, diff projects,
convert duplicate files to NTFS hardlinks, archive projects to zip, and build
incremental patch zips between two build folders.

Windows only (hardlinks and the recycle bin are NTFS/Win32 features).
All output is UTF-8 English. Zero results (no duplicates, no differences)
are normal successes, not errors.

## CLI path

```bash
# Default publish layout (relative to this skill directory)
<skill_dir>/bin/ujanitor.exe <command> [options]

# Or directly when on PATH
ujanitor <command> [options]

# Help
ujanitor --help
ujanitor lib clean --help
```

Global options, accepted both before and after the subcommand:

- `--json` — print a single JSON document on stdout instead of text
- `--out FILE` — write full results as JSON to FILE (stdout keeps a capped text view or a pointer)
- `--progress` — force progress lines on stderr (default: only when stderr is a terminal)

## Commands

```bash
# Read-only analysis — run freely
ujanitor find "D:\" "E:\" --depth 4
ujanitor find "D:\Games" --library-sizes
ujanitor lib scan "D:\Games" --depth 3
ujanitor build "D:\Builds"
ujanitor guid "D:\Games\MyProject"
ujanitor diff "D:\Games\MyProject" "E:\Backup\MyProject"
ujanitor dup scan "D:\Projects" --min-size 1MB
ujanitor patch "D:\Builds\MyGame_v1" "D:\Builds\MyGame_v2" --preview

# Destructive — PREVIEW first, then ask the user, then add --execute
ujanitor lib clean "D:\Games\MyProject"            # preview: what would be deleted
ujanitor lib clean "D:\Games\MyProject" --execute  # delete Library + caches (permanent)
ujanitor dup link "D:\Projects"                    # preview: keep/link plan per group
ujanitor dup link "D:\Projects" --execute          # replace duplicates with hardlinks

# Non-destructive (writes zips, never touches sources)
ujanitor archive "D:\Games\ProjA" "D:\Games\ProjB" -o "E:\Archives"
ujanitor archive "D:\Games\ProjA" -o "E:\Archives" --single
ujanitor patch "D:\Builds\MyGame_v1" "D:\Builds\MyGame_v2" -o "E:\Patches"
ujanitor patch "D:\Builds\MyGame_v1" "D:\Builds\MyGame_v2" -o "E:\Patches\MyGame_v2_patch.zip"
```

| Command | Purpose |
|---|---|
| `find <roots...>` | Discover Unity projects under one or more trees: Unity version, Library presence, VCS, last asset write (`--library-sizes` optional) |
| `lib scan <root>` | List Unity projects under a tree with Library and cache sizes |
| `lib clean <project...>` | Delete Library + selected caches of the given projects (`--include temp,logs,obj,usersettings` or `none`; `--recycle-bin` optional) |
| `build <root>` | List Unity build folders (exe + `_Data`) with Unity versions and sizes |
| `guid <project>` | Find GUIDs shared by multiple assets, grouped by status |
| `diff <projectA> <projectB>` | Compare two projects by GUID: only-A / only-B / moved / changed |
| `dup scan <root>` | Find duplicate files (`--min-size`, `--exclude` extra dir names) |
| `dup link <root>` | Replace duplicates with hardlinks to the keeper (alphabetically first path) |
| `archive <project...>` | Zip projects (`-o` output dir; `--single` one zip incl. misc files under `--root`; `--fastest`; `--no-skip-compressed`) |
| `patch <old> <new>` | Incremental diff zip of added/changed files between two build folders (`--preview` analyzes only; `-o` takes a .zip path or a directory; `--overwrite`; `--fastest`; `--no-skip-compressed`) |

## Exit codes

- `0` — success, including zero results ("No duplicate GUIDs found" is a healthy answer)
- `1` — usage error; the message already contains how to fix it
- `2` — runtime failure or cancelled
- `3` — partial failure in a batch action; per-item reasons are in the output

## Safety rules — follow exactly

1. Read-only commands (`find`, `lib scan`, `build`, `guid`, `diff`, `dup scan`,
   `patch --preview`) and `archive` / `patch` zip writing: run directly, no
   confirmation needed.
2. `lib clean --execute` and `dup link --execute`: run the preview first
   (same command without `--execute`), show the user what will happen and the
   totals, and get explicit confirmation BEFORE adding `--execute`.
   `lib clean` is permanent by default; pass `--recycle-bin` if the user wants
   recoverability.
3. Deleting Unity build folders: ujanitor intentionally has no delete command
   for builds — removal is plain shell work. Each `ujanitor build` output line
   prints the exact `rm -rf` command; ask the user before running it (it is
   outside this skill's allowed-tools on purpose, so the harness will prompt).
4. `dup link` refuses to hash an entire drive without `--min-size`; use that
   refusal message as guidance rather than working around it.

## Reading output

- stdout carries the data (text lines or, with `--json`, one JSON document);
  progress and chatter go to stderr — parse stdout only. Progress lines carry
  a phase label plus `done/total` with a percentage where the total is known
  and elapsed time, e.g. `[diff] comparing 256/400 (64%), 7 differences, 4s elapsed`.
- Text output caps at 50 item lines and prints an escape-hatch line telling
  you how to get everything (`--out FILE` or `--json`).
- Field dictionary and JSON shapes per command: `references/OutputReference.md`
- Deeper scenarios (whole-disk dedup planning, large archives, cross-project
  investigations): `references/Workflows.md`
