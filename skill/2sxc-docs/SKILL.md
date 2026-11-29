---
name: 2sxc-docs
description: Local, pruned 2sxc v20+ documentation (guides + C#/JS API reference) in Markdown. Use when writing or reviewing 2sxc code (Razor, RazorTyped, AppCode, ITypedItem, CustomItem, Kit services, DataSources, WebApi, toolbars, formulas) for DNN or Oqtane, or when asked how a 2sxc API behaves.
---

# 2sxc docs (local, v20+)

<!-- Replace DOCS_ROOT with the absolute path to your build output, e.g. C:/src/2sxc-docs-4ai/out/2sxc-docs -->
Docs root: `DOCS_ROOT/`

1. **Read `DOCS_ROOT/core.md` first** (about 4k tokens). It has the signatures of the core types (RazorTyped, ITypedItem, ITyped, ITypedModel, ServiceKit16) and the coding conventions. Many questions are answered right there.
2. If not, search: `grep -ril "<term>" DOCS_ROOT` (e.g. `ITypedItem`, `Kit.Toolbar`, `MyModel`). Read only the matching files.
3. To browse instead: `INDEX.md` (areas), `guides/<area>/_index.md` (one line per page), `api/dotnet/_index.md` (one line per C# type), `api/js/_index.md`.

Rules:

- One API type per file: `api/dotnet/<Namespace>.<Type>.md`, holding the signature, summary, members, and the "Common parameters" shared by its members.
- Only modern APIs are kept: RazorTyped/CodeTyped/ApiTyped, typed data (`ITypedItem`, `CustomItem`, `MyModel`), `AppCode`, `Kit.*`. Legacy dynamic APIs (`Razor12/14`, `AsDynamic`, `Dnn.*` base classes) were removed. Don't suggest them. If existing code uses them, see `guides/net-code/api-compare/` and `guides/abyss/releases/history/v20/` for migration.
- Members marked `(WIP)` may change. Mention that when you rely on one.
- `manifest.json` records the source commit and build date. If the docs seem out of date, say so. Rebuild with `dotnet run build-docs.cs` in the 2sxc-docs-4ai folder.
