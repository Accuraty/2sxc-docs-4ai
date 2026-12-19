---
name: 2sxc-docs
description: Local, pruned 2sxc v20+ documentation (guides + C#/JS API reference) in Markdown, plus a per-app summary of each 2sxc app's content types and generated models. Use when writing, reviewing or explaining 2sxc code (Razor, RazorTyped, AppCode, ITypedItem, CustomItem, Kit services, DataSources, WebApi, toolbars, formulas) for DNN or Oqtane, when asked how a 2sxc API behaves, or when starting or continuing work inside a 2sxc app folder (.../2sxc/<app>/ with AppCode, App_Data or .cshtml views).
---

# 2sxc docs (local, v20+) and app summaries

<!-- Installed by install-skill.cs, which fills in the paths. Edit skill/2sxc-docs in the 2sxc-docs-4ai repo and re-run it; don't edit installed copies. -->
Docs root: `DOCS_ROOT/`

## 0. Working in a specific app? Check its summary first

Do this once per app per session, before writing code for that app. Skip it for general 2sxc questions.

1. Find the app root: the folder holding the app's views, `AppCode/` and `App_Data/`. DNN: `.../Portals/<n>/2sxc/<AppName>/`. Oqtane: `.../2sxc/<AppName>/` under the site's content folder.
2. Run: `dotnet run "TOOL_ROOT/app-summary.cs" -- "<appRoot>" --check`
3. Act on the `STATUS <n>` line it prints. The exit code is the same number, but some agent shells only report "failed" or 1.

| Status | Meaning | Do this |
|---|---|---|
| 0 | Summary is current | Read the summary file it names (`<project>/.ai/2sxc/<app>.md`). |
| 10 | Summary missing or out of date | Run the same command without `--check`, then read the summary. |
| 20 | `App_Data`/`AppCode` missing locally | Stop. Give the human the refresh checklist from `references/first-use.md`. Don't guess type or field names. |
| 21 | Refresh looks incomplete or out of order | Show the human the issues it printed and the checklist. If they say to use what's there, run without `--check`. |

If `dotnet` can't run here (sandbox, permissions), ask the human to run the command. If a summary file already exists, you may read it, but say it may be out of date.

The summary is generated, small (about 1-2k tokens) and committed in the project. Never edit it by hand; re-run the command.

## 1. Then the docs

1. **Read `DOCS_ROOT/core.md`** (about 4k tokens) for 2sxc API questions. It has the signatures of the core types (RazorTyped, ITypedItem, ITyped, ITypedModel, ServiceKit16) and the coding conventions.
2. If that's not enough, search the docs folder for the term (e.g. `ITypedItem`, `Kit.Toolbar`, `MyModel`) with your search tool, and read only the matching files.
3. To browse instead: `INDEX.md` (areas), `guides/<area>/_index.md` (one line per page), `api/dotnet/_index.md` (one line per C# type), `api/js/_index.md`.

Order of truth: the app summary (names in this app), then `core.md`, then the docs.

## Rules

- Use the app's typed models (`AppCode.Data.<Type>`) and their property names from the summary. Don't invent fields.
- Never edit `*.Generated.cs`. Extend the `partial` class in a separate file next to it. If a content type changed, ask the human to regenerate (checklist in `references/first-use.md`).
- One API type per file: `api/dotnet/<Namespace>.<Type>.md`, with the signature, summary, members, and the "Common parameters" its members share.
- Only modern APIs are kept: RazorTyped/CodeTyped/ApiTyped, typed data (`ITypedItem`, `CustomItem`, `MyModel`), `AppCode`, `Kit.*`. Legacy dynamic APIs (`Razor12/14`, `AsDynamic`, `Dnn.*` base classes) were removed. Don't suggest them. If existing code uses them, see `guides/net-code/api-compare/` and `guides/abyss/releases/history/v20/` for migration.
- Members marked `(WIP)` may change. Say so when you rely on one.
- `DOCS_ROOT/manifest.json` records the docs' source commit and build date. If the docs seem out of date, say so. Rebuild with `dotnet run build-docs.cs` in `TOOL_ROOT`.
