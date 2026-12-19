# Release notes

This project uses [Semantic Versioning](https://semver.org). The version is set in `build-docs.cs` and `app-summary.cs` (`Tool.Version`) and written to each build's `manifest.json` and `INDEX.md`, and to each app summary.

## 0.10.0 (2026-12-19)

The skill now works in Codex as well as Claude Code, and it knows about *your* app, not only 2sxc in general ([#1](https://github.com/Accuraty/2sxc-docs-4ai/issues/1)).

### Features

- **`install-skill.cs`** installs the skill for Claude Code (`~/.claude/skills`) and Codex (`~/.codex/skills`, also used by T3 Code's Codex threads) from the one template, with your paths filled in. It's re-runnable and reports `created`/`updated`/`unchanged`. `--agents` also installs into `~/.agents/skills`; `--check` and `--uninstall` are there too. It replaces the copy-and-paste commands of usage Step 5.
- **`app-summary.cs`** writes a compact summary of one 2sxc app to `<project>/.ai/2sxc/<app>.md`. It reads `App_Data/app.xml`, `app.json`, `AppCode/code-generator.log`, the generated models, base classes and views, and lists content types with their fields, the typed model for each, dropdown values, views, queries, extensions and hand-written `AppCode`. It never copies content values or the generator's user name. Output is deterministic. A real app of 6 content types and 2 MB of `app.xml` summarizes to about 1.5k tokens.
  - `--check` reports `STATUS 0` (current), `10` (missing or out of date), `20` (`App_Data`/`AppCode` missing: refresh the app) or `21` (Save State came before Generate Code, or a generator never ran).
  - It handles generator names of v19–v21 (`CSharpDataModelsGenerator` and `CSharpTypedDataModelsGenerator`), and the Web API generator, which doesn't write to the log.
  - Two apps with the same folder name in one project (e.g. `Content` in two portals) get separate files.
- **The skill** gained a "step 0" for working inside an app: run the check, act on the `STATUS` line, read the summary first, and never edit `*.Generated.cs`. The human-only refresh checklist (Data, Views and Web API Copilot "Generate Code", then App-State "Save State", then copy `App_Data` and `AppCode` down) is in `references/first-use.md`, loaded only when needed. Search instructions no longer assume `grep`.
- [README-USAGE.md](README-USAGE.md): Step 5 is one command. Step 4 adds narrow Claude Code allow rules for the summary script only. There's a new section, "Starting work on a 2sxc app".
- `tests/run.cs`: 38 end-to-end checks for both scripts, using a made-up sample app and a golden summary.
- VS Code tasks: install/check the skill, summarize an app, run the tests.

### Upgrading from 0.9.0

1. `git pull`, then `dotnet run build-docs.cs`.
2. `dotnet run install-skill.cs`. It replaces the hand-copied skill (`updated`) and adds the Codex copy.
3. Add the two `dotnet run "…/app-summary.cs"` allow rules to `~/.claude/settings.json` ([README-USAGE Step 4](README-USAGE.md#step-4-let-claude-code-read-the-docs-and-check-app-summaries-without-asking)).
4. Start new agent sessions.

### Verified

- Codex CLI 0.172: lists the skill. It ran the check, wrote and read the summary, and used the right model and property names. With `App_Data` missing, it stopped and gave the refresh checklist word for word.
- Claude Code: the same flow with the narrow allow rules from Step 4. The rule blocks other `dotnet run` scripts.
- Real DNN client apps on 2sxc v19, v20 and v21, run locally only, returned the expected statuses (10, 20, 21) and correct summaries.
- Reviewed in 5 rounds by GPT 6.3 Astra. The fixes made the installer stricter: it rejects conflicting flags and a `--target` with no folder, and it never touches a folder whose `SKILL.md` front matter doesn't name exactly this skill. They also made the summary's "current" check byte-exact and its timestamps culture-independent.

### Known limitations

- Oqtane apps haven't been tested. Any folder with `App_Data/app.xml` and `AppCode/` containing generated `Data/*.Generated.cs` models works as an app root; without those models the check reports `STATUS 20`.
- `code-generator.log` times end in `Z` but appear to be server-local time, so they're read in the App-State export's offset. On a server that really logs UTC, `STATUS 21` can be a false alarm; say "use what's there".
- The Web API generator writes no log line, so the script only checks that its generated file exists.
- The refresh itself (Admin UI and copying the folders down) stays manual; only the human can do it.
- Claude Code's allow rules in Step 4 are added by hand; the installer doesn't edit `settings.json`.

### How it was built

Built by **Claude Opus 5.5** in Claude Code, through issue [#1](https://github.com/Accuraty/2sxc-docs-4ai/issues/1) and PR [#2](https://github.com/Accuraty/2sxc-docs-4ai/pull/2). It inspected real apps' `App_Data` and `AppCode` for the formats, tested with Codex and Claude Code sessions, and had each round reviewed by **GPT 6.3 Astra** (OpenAI) in Codex. Accuraty answered the design questions:
- the summary comes from a script, not from the agent
- it's committed in `.ai/2sxc/`
- the installer is a .NET file-based app
- no changes to the project's `AGENTS.md`/`CLAUDE.md`

The prompts:

> Please add an Issue on GitHub, we need to make sure or verify that the skill is visible, findable, and usable in Codex and by other agents/models when working in T3 Code.
>
> We need to add to the skill some kind of "first use in an old or new project" to check for 2sxc's special folders within the app. So this only matters when starting work on each or any app and does not need to be done prior to that point (it is not a project setup, refresh, or update step).
>
> Because these projects always have a remote (staging OR production) environment, it is important to get a fresh local copy of the /2sxc/[appname]/App_Data and /AppCode folders... AFTER the App_Data folders have been updated. As far as I know, this can only be done by the human as a manual process in the 2sxc [appname] Admin UI. […]
>
> Once these files are downloaded, the skill should have the agent create or re-create an agent-friend compact summary of the information for quick (or token reduced) use.

> install the skill for Codex now. Then make a plan to solve for all of issue #1. I am available for questions.

> go ahead with the installer and skill rewrite and then work this all the way through to completion, when ready, get this into one or more PRs

> Please use GPT 6.3 Astra as a sub-agent for any type of reviews.


## 0.9.0 (2026-11-29)

The first public release. It works on the current docs, and the pruning rules will likely be tuned as people use it and send feedback before 1.0.

### Features

- A single-file .NET 10 C# app (`dotnet run build-docs.cs`). The only dependency is AngleSharp 1.11.0.
- Makes a shallow, sparse clone of [2sic/2sxc-docs](https://github.com/2sic/2sxc-docs) and updates it on each run. Use `--no-fetch` to rebuild offline.
- Guides (DocFX Markdown) are converted to plain Markdown:
  - `[!include]` and `[!code-*]` are inlined.
  - `xref:`, `<xref:>` and `@uid` links become relative `.md` links. Links to dropped pages become plain text, and "Moved to" stubs work as aliases.
  - HTML, images, styles, `History` sections and shortlinks are stripped.
- The C#/JS API reference (generated HTML) becomes one compact Markdown file per type:
  - Signatures, summaries and remarks are kept, plus only the parameters that have descriptions.
  - Inherited-member lists are collapsed to the types they come from.
  - Parameter docs that repeat across members are listed once under "Common parameters".
- Legacy content (pre-v20) is pruned with rules in `prune-rules.json`: paths, version folders (include targets too), section headings, old version notes, legacy code blocks, legacy-dominated pages, and API types/members marked `[Obsolete]`, `[PrivateApi]` or `[InternalApi_DoNotUse…]`. `[WorkInProgressApi]` is kept and marked `(WIP)`.
- Navigation is layered: `INDEX.md` (about 200 tokens), then per-area `_index.md` files, then the pages.
- `manifest.json` records the source commit and rules hash. A build report next to the output lists everything that was dropped, and why.
- Output is deterministic: the same source and rules give byte-identical files.
- A Claude Code skill template is in `skill/2sxc-docs/`.
- Each build writes `llms.txt`, the conventional entry point for agents.
- Each build writes `core.md`, a cheat sheet of about 4k tokens. It is generated from the API files, so it can't go stale, and lists member signatures with one-line summaries for the types in `prune-rules.json` → `core.types`. `NoParamOrder npo = default` is shortened to `…npo…`, with the named-parameter rule stated once. The skill reads it first.
- [README-USAGE.md](README-USAGE.md): step-by-step setup for Claude Code (read permissions, skill, verification) and other agents, plus a comparison of ways agents can read the docs.
- Optional Cloudflare Workers deploy (`deploy/`): static assets plus a small Worker with content negotiation. Agents get raw Markdown (`Accept: text/markdown` or `?raw`) and browsers get server-rendered HTML (marked 18.2.0, raw HTML escaped, strict CSP, `noindex`). Account, domain and token come from a git-ignored `deploy/.env`, so anyone can deploy to their own account.
- A VS Code workspace (`2sxc-docs-4ai.code-workspace`) with build, dump, preview and deploy tasks.

### Stats on 2sic/2sxc-docs @ `d28917ee42` (2026-11-27)

- Guides: 578 kept, 179 dropped. API types: 307 kept, 499 dropped.
- About 1.03M tokens in, about 625k tokens out (estimated at 4 characters per token). A typical lookup reads only the index, one area index and a few files.
- 4,356 internal links, none broken. A build takes about 4 seconds once the source is cached.

### Known limitations

- Legacy detection is heuristic. Check the build report after each docs update.
- The API reference is parsed from the HTML that DocFX generates. A change to the upstream DocFX template could need parser updates.
- Token counts are estimates (4 characters per token), not real tokenizer counts.

### How it was built

The first version was written by **Claude Opus 5.5** (Anthropic), working in Claude Code. It looked through the upstream repo structure, designed the approach, wrote and debugged the script, and checked the output (link integrity, deterministic output, false-positive drops). Accuraty reviewed and directed the work.

The prompt that started it:

> I use the docs for 2sxc programming often and they are not compacted or A.I. friendly. I am considering converting and storing the compacted and .md version locally using the 2sic/2sxc-docs repo as the starting point. Since they change over time I'd like to be able to redo this, right now v20 to v23 matters. I need a .NET 10 C# script that can prune out all the legacy stuff. The goal is to make a token optimized version that the AI/agents/models can use across projects in my agentic coding efforts. What would be the best way to do that?

The follow-up prompt that prepared it for publishing (version number, license, contribution guidance, these notes):

> This is looking good. I am planning to share this as a public repo on GitHub; `/Accuraty/2sxc-docs-4ai`. Can you add a version number 0.9.0 since it may get some improvements due to usage or feedback. What license should I use for open-source? Lets include the recommendation that people fork it and if they'd like to contribute, do a PR.
>
> Please add an initial release notes file. Lets record the prompt that was used to build this as well as giving credit to Claude Opus 5.5.
