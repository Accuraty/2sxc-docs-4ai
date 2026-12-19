# 2sxc-docs-4ai

**Version 0.10.0** · [Usage guide](README-USAGE.md) · [Release notes](RELEASE-NOTES.md) · [MIT License](LICENSE) · Hosted copy: <https://2sxc-docs.accu4.ai>

Builds a pruned Markdown copy of the [2sxc docs](https://github.com/2sic/2sxc-docs) that AI agents can use cheaply. It keeps the 2sxc v20+ guides and the C#/JS API reference, and drops legacy content. Re-run it whenever the upstream docs change.

> **New here?** Follow **[README-USAGE.md](README-USAGE.md)**. It has six steps, from cloning to Claude Code and Codex reading the docs in every project, plus what happens the first time an agent works on one of your 2sxc apps.

## What's in this repo

| File / folder | What it is |
| --- | --- |
| [build-docs.cs](build-docs.cs) | The tool: a single-file .NET 10 C# app (`dotnet run build-docs.cs`) |
| [prune-rules.json](prune-rules.json) | All pruning rules and the cheat-sheet type list. Edit this, not the code. |
| [README-USAGE.md](README-USAGE.md) | Step by step: connect the docs to Claude Code, Codex and other agents, keep them current, start work on an app |
| [install-skill.cs](install-skill.cs) | Installs the skill for Claude Code and Codex with your paths (`dotnet run install-skill.cs`) |
| [app-summary.cs](app-summary.cs) | Summarizes one 2sxc app's `App_Data` + `AppCode` into `.ai/2sxc/<app>.md` for agents |
| [skill/2sxc-docs/](skill/2sxc-docs/) | The agent skill template: [SKILL.md](skill/2sxc-docs/SKILL.md) and the app refresh checklist in [references/first-use.md](skill/2sxc-docs/references/first-use.md) |
| [tests/](tests/) | End-to-end tests for the two scripts above (`dotnet run tests/run.cs`), with a made-up sample app |
| [deploy/](deploy/) | Optional Cloudflare Workers hosting. Instructions in [deploy/README.md](deploy/README.md). |
| [2sxc-docs-4ai.code-workspace](2sxc-docs-4ai.code-workspace) | VS Code workspace with build, dump, skill, app-summary, test, preview and deploy tasks |
| [RELEASE-NOTES.md](RELEASE-NOTES.md) | Versions, changes, and the prompts this was built from |
| [LICENSE](LICENSE) | MIT (the tool only; the docs content belongs to 2sic) |

## Build

```powershell
git clone https://github.com/Accuraty/2sxc-docs-4ai.git
cd 2sxc-docs-4ai
dotnet run build-docs.cs                 # fetch latest docs and rebuild out/2sxc-docs
dotnet run build-docs.cs -- --no-fetch   # rebuild from the cached source (tune rules offline)
dotnet run build-docs.cs -- --no-fetch --dump net-code/razor/index.md   # show one page before/after cleaning
```

You need the .NET 10 SDK and git. The first run makes a shallow, sparse clone into `.cache/2sxc-docs` (about 4s per build after that). Then install the skill with `dotnet run install-skill.cs` ([usage Step 5](README-USAGE.md#step-5-install-the-skill)).

Other commands:

```powershell
dotnet run install-skill.cs                  # install/update the skill for Claude Code + Codex (-- --check, --uninstall, --agents)
dotnet run app-summary.cs -- "<appFolder>"   # summarize one 2sxc app into <project>/.ai/2sxc/<app>.md (-- --check)
dotnet run tests/run.cs                      # end-to-end tests for the two scripts above
```

> **Why the generated docs aren't in this repo:** the upstream 2sic/2sxc-docs repo has no published license, so this repo only ships the tool. Everyone builds their own copy locally. `out/` is git-ignored.

## What it does

| Source | Becomes |
| --- | --- |
| `docs-src/pages/**/*.md` (DocFX) | `guides/**.md`: includes and code-includes inlined, `xref:`/`@uid` links rewritten to relative `.md` links, HTML/images/styles stripped, DocFX alerts turned into `**Note:**` |
| `docs/api/dot-net/*.html`, `docs/api/js/*.html` (generated) | `api/dotnet/<Type>.md`, `api/js/<Type>.md`: signature, summary, remarks, and only the parameters that have descriptions. Inherited-member lists are collapsed to the declaring types. Parameter docs repeated across members are listed once under "Common parameters". |
| | `INDEX.md` → `guides/<area>/_index.md` and `api/*/_index.md` (one line per page or type) |
| | `core.md`: about a 4k-token cheat sheet of the most-used types' signatures (RazorTyped, ITypedItem, ITyped, ITypedModel, ServiceKit16), generated each build; types set in `prune-rules.json` → `core` |
| | `llms.txt`: the standard entry point for agents fetching over HTTP |
| | `manifest.json` (tool version, source commit, rules hash, token estimates) |
| | `out/2sxc-docs.build-report.md`: everything dropped, and why (kept outside the docs folder so agents don't grep it) |
| A 2sxc app's `App_Data/app.xml`, `AppCode/**/*.Generated.cs`, `code-generator.log`, views (via `app-summary.cs`) | `<project>/.ai/2sxc/<app>.md` in *your* project: content types and fields, typed models, dropdown values, views, queries, base classes, hand-written `AppCode`. About 1–2k tokens, no content values. Committed with the project. |

## Pruning (all in `prune-rules.json`)

- **Paths:** contributor docs, `obsolete/`, `pre-v15/`, `api-dynamic/`, DB scripts, data formats, duplicate "all changes" pages.
- **Versions:** release-history folders below `v20`. Includes of those folders are skipped too.
- **Sections:** `History`, `Shortlink`, and headings that say obsolete, deprecated, legacy, or "before v1x".
- **Version notes:** "new in v16.01"-style notes below `dropVersionNotesBelow`. v20+ notes are kept.
- **Code blocks:** any fence using `Razor12/14`, `Code12/14`, `Api12/14`, `AsDynamic(`, `AsList(`, `SexyContent`, `@Content.`, `dynamic x =`, and similar. The exception is `api-compare/` and the release notes, which show old vs new code on purpose.
- **Pages:** dropped when they have ≥ `dropPageLegacyThreshold` legacy hits and no modern API (`RazorTyped`, `ITypedItem`, `MyItem`, `Kit.`, `AppCode`, …), or when they are empty after pruning. "Moved to" stubs become link aliases.
- **API types/members:** dropped for `[Obsolete]`, `[PrivateApi]` or `[InternalApi_DoNotUse…]`, and for legacy types (`Custom.Dnn.*`, `Razor12/14`, `IDynamic*`, `*.Sys.*`). `[WorkInProgressApi]` is kept and marked `(WIP)`.

After a docs update, read the build report to tune the rules. Tip: if you put your *private* fork's `out/` under git, `git diff` after each rebuild shows exactly what changed in the docs.

## Use it from any project

**[README-USAGE.md](README-USAGE.md)** has the full steps. In short:

- **Claude Code and Codex** (also Codex threads in T3 Code): run `dotnet run install-skill.cs` to install the skill for both. For Claude Code, also add the read and `app-summary.cs` allow rules to `~/.claude/settings.json` ([Step 4](README-USAGE.md#step-4-let-claude-code-read-the-docs-and-check-app-summaries-without-asking)). The skill reads `core.md` first, searches the rest only when needed, and loads only for 2sxc tasks.
- **Your app, not just 2sxc:** the first time an agent works on a 2sxc app, the skill runs `app-summary.cs`. If the app's `App_Data`/`AppCode` are missing or half-refreshed, it gives you the Admin UI refresh checklist. Otherwise it writes a 1–2k-token summary to `.ai/2sxc/<app>.md` (content types, typed models, views, base classes) and reads it. See [Starting work on a 2sxc app](README-USAGE.md#starting-work-on-a-2sxc-app).
- **Agents without skills (Copilot, Cursor):** add a few lines to the project's `AGENTS.md` that point at `core.md`, the docs folder and the app summary.
- **Over HTTP / cloud agents:** point agents at a hosted copy's `/llms.txt`. Accuraty runs one at <https://2sxc-docs.accu4.ai/llms.txt>.

## Optional: host it on Cloudflare Workers

`deploy/` contains a small Worker that serves the output. Agents get raw Markdown (`Accept: text/markdown` or `?raw`) and browsers get rendered HTML. It deploys to your own Cloudflare account and domain, with settings in a git-ignored `deploy/.env`. See **[deploy/README.md](deploy/README.md)**.

## Working in VS Code

Open `2sxc-docs-4ai.code-workspace`. It shows three folders (the tool, the generated output, and the upstream source as read-only) and has tasks for build (`Ctrl+Shift+B`), offline build, page dump, build report, skill install/check, app summary, tests, local preview, and deploy.

## Fork it and contribute

The best way to use this is to **fork it**. You get your own copy to run and to tune `prune-rules.json` for the 2sxc versions and platforms (DNN, Oqtane) you work with.

If you improve something that would help others, such as a better legacy rule, a parser fix after a DocFX template change, or a new output format, **please open a pull request**. Include:

- what changed and why
- the build summary line (`Guides kept …, API types kept …, ~Tokens …`) before and after
- for changes to `install-skill.cs` or `app-summary.cs`, a passing `dotnet run tests/run.cs` (and an updated golden file if the summary format changed: `-- --update`)
- for rule changes, a few examples from the build report of pages or blocks that are now kept or dropped

Bugs and ideas are welcome as [GitHub issues](https://github.com/Accuraty/2sxc-docs-4ai/issues).

## Credits

- The documentation content is by [2sic](https://github.com/2sic) and the 2sxc community, from [2sic/2sxc-docs](https://github.com/2sic/2sxc-docs).
- Built with **Claude Opus 5.5** (Anthropic) in Claude Code. Version 0.10.0 was reviewed by **GPT 6.3 Astra** (OpenAI) in Codex. The prompts for each version are in the [release notes](RELEASE-NOTES.md).
- Maintained by [Accuraty](https://github.com/Accuraty).
