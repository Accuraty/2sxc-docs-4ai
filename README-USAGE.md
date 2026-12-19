# Using the docs with your coding agents

This guide gets the optimized 2sxc docs into Claude Code, Codex (including Codex threads in T3 Code) and other agents on your own machine, so every project can use them. Do **Setup** once, in order. Then use **Keep it current** whenever the 2sxc docs change, and **Starting work on a 2sxc app** the first time you (or an agent) work on each app.

Everything here is local: no network calls, no prompts, no extra cost.

## Setup (once, about 10 minutes)

### Step 1: Install the prerequisites

- [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0). Check with `dotnet --version` (10.x).
- [git](https://git-scm.com/downloads). Check with `git --version`.

### Step 2: Clone and build

```powershell
git clone https://github.com/Accuraty/2sxc-docs-4ai.git
cd 2sxc-docs-4ai
dotnet run build-docs.cs
```

The last line it prints is `Output: <path>\out\2sxc-docs`.

### Step 3: Copy your docs path

Run this in the `2sxc-docs-4ai` folder and copy the result. The later steps call it **your docs path**.

```powershell
(Resolve-Path out/2sxc-docs).Path -replace '\\','/'
```

Example result: `C:/src/2sxc-docs-4ai/out/2sxc-docs`. On macOS/Linux, use `realpath out/2sxc-docs`.

### Step 4: Let Claude Code read the docs and check app summaries without asking

Open your **user** settings file, `~/.claude/settings.json` (on Windows: `C:\Users\<you>\.claude\settings.json`). Merge in this `permissions` block. Replace `C:/src/2sxc-docs-4ai` with the folder you cloned into (your docs path minus `/out/2sxc-docs`):

```json
{
  "permissions": {
    "additionalDirectories": ["C:/src/2sxc-docs-4ai/out/2sxc-docs"],
    "allow": [
      "Read(//c/src/2sxc-docs-4ai/out/2sxc-docs/**)",
      "PowerShell(dotnet run \"C:/src/2sxc-docs-4ai/app-summary.cs\":*)",
      "Bash(dotnet run \"C:/src/2sxc-docs-4ai/app-summary.cs\":*)"
    ]
  }
}
```

- `additionalDirectories` uses the normal path.
- The `Read(...)` rule starts with `//` followed by the path. On Windows, write the drive as `//c/` (lowercase, no colon). On macOS it looks like `//Users/you/src/...`.
- The two `dotnet run` rules let the skill check app summaries (see [Starting work on a 2sxc app](#starting-work-on-a-2sxc-app)) without asking. They allow only that one script; keep the quotes exactly as shown. On Windows, Claude Code runs commands with PowerShell; on macOS/Linux, with Bash. Keeping both is harmless.
- If the file already has a `permissions` block, add these entries to it instead of making a second one.

The `Read` rule also covers searching (Grep/Glob), so agents never stop to ask before reading the docs.

Codex needs no settings in its usual `workspace-write` sandbox: it reads the docs folder and runs the script there. (Tested with `codex exec -s workspace-write`. In read-only mode it can still read the docs, but it will ask you to run the script.)

### Step 5: Install the skill

The skill tells agents where the docs are, what to read first, how to check an app's summary, and to avoid legacy APIs. Agents load it only when a task involves 2sxc, so it costs nothing in other projects.

In the `2sxc-docs-4ai` folder:

```powershell
dotnet run install-skill.cs
```

It fills in your paths and installs the skill for **Claude Code** (`~/.claude/skills/2sxc-docs`) and **Codex** (`~/.codex/skills/2sxc-docs`, which T3 Code's Codex threads use too). It prints `created`, `updated` or `unchanged` for each.

- `-- --agents` also installs into `~/.agents/skills`, a shared folder some other agents read.
- `-- --check` changes nothing and exits 1 if a copy is missing or out of date.
- `-- --uninstall` removes the installed copies.
- It honors `CLAUDE_CONFIG_DIR` and `CODEX_HOME` if you've set them.

Re-run it after pulling a new version of this repo. Never edit the installed copies; edit `skill/2sxc-docs/` and re-run.

### Step 6: Check that it works

Start a new Claude Code or Codex session, open **any** 2sxc project, and ask:

> Using the 2sxc docs, what are the parameters of ITypedItem.Picture?

You should see it:

1. Read `core.md` from your docs path without asking for permission.
2. Open `api/dotnet/ToSic.Sxc.Data.ITypedItem.md` for the details.
3. Answer with the typed API only, with no `AsDynamic` and no `Razor14`.

If it asks for permission, recheck the paths in Step 4. If it doesn't use the docs at all, run `dotnet run install-skill.cs -- --check`, start a new session, and mention "2sxc" in your question.

To check Codex without opening an editor: `codex exec "List your skills related to 2sxc."` should name `2sxc-docs`.

**Optional, to try the app check:** in a project that has a 2sxc app, ask "I'm starting work on the `<AppName>` app; which content types and model classes does it have?" The agent should run `app-summary.cs --check` and either write and read `.ai/2sxc/<AppName>.md` or give you the refresh checklist (see [Starting work on a 2sxc app](#starting-work-on-a-2sxc-app)). Claude Code shouldn't ask before running it if Step 4 is in place.

## Keep it current

When 2sxc publishes doc changes (or once a week):

```powershell
cd 2sxc-docs-4ai
dotnet run build-docs.cs
```

That's all. The path stays the same, so the settings and skill keep working. `out/2sxc-docs/manifest.json` shows which upstream commit you have.

In VS Code, open `2sxc-docs-4ai.code-workspace` and press `Ctrl+Shift+B` for the same thing.

### Updating this tool

When this repo gets a new version (see [RELEASE-NOTES.md](RELEASE-NOTES.md)):

```powershell
cd 2sxc-docs-4ai
git pull
dotnet run build-docs.cs
dotnet run install-skill.cs
```

The last line updates the installed skill for Claude Code and Codex. Then start new agent sessions. Check the release notes for any new settings, such as the Step 4 rules added in 0.10.0.

Coming from **0.9.0**, where you copied the skill by hand: `install-skill.cs` replaces that copy (it reports `updated`), adds Codex, and adds the `references/` file. Also add the two `dotnet run` rules from Step 4.

## Starting work on a 2sxc app

The docs explain 2sxc in general. Your app's own content types, typed models and base classes live in its `App_Data` and `AppCode` folders, and only the remote (staging or production) site has the current ones. So the first time you or an agent work on an app, in a new or old project, bring them down and summarize them. This is per app, when you start on it; it's not part of Setup or Keep it current.

You don't have to remember any of this: the skill runs the check and tells you what to do. What happens:

1. **The agent runs the check.** It finds the app folder (DNN: `Portals/<n>/2sxc/<AppName>/`) and runs `dotnet run app-summary.cs -- <appFolder> --check`.
2. **If the folders are missing (`STATUS 20`) or look half-refreshed (`STATUS 21`), the agent stops and asks you to refresh the app.** In the remote site's 2sxc **Admin** for the app, with all defaults:
   1. **Data → Copilot**: click **Generate Code**.
   2. **Views → Copilot**: click **Generate Code**.
   3. **Web API → Copilot**: click **Generate Code**.
   4. **Import/Export → App-State Git Sync**: click **Save State**.
   5. Copy both remote folders over the local ones: `/2sxc/<AppName>/App_Data` and `/2sxc/<AppName>/AppCode`.

   Then tell the agent it's done. Saving the state last matters: it makes both folders describe the same moment. If you know the local copy is good enough, say "use what's there" instead.
3. **The agent writes the summary** to `<project>/.ai/2sxc/<AppName>.md` (`STATUS 10`) and reads it. It's about 1–2k tokens: content types and fields, the typed model for each, dropdown values, views, queries, base classes and your hand-written `AppCode`. It never copies your content.
4. **Later sessions** run the same check, get `STATUS 0` and just read the summary. If `App_Data` or `AppCode` changed, the check says so and the summary is rebuilt.

**Commit `.ai/2sxc/`** in the project. It's small, it's the same for every agent, and it helps a fresh clone, where generated `AppCode/*.cs` files are often git-ignored. Don't edit it by hand; re-run the script.

To run it yourself (in the `2sxc-docs-4ai` folder, or with the full path to `app-summary.cs`):

```powershell
dotnet run app-summary.cs -- "C:/src/MyProject/dnn/Portals/0/2sxc/MyApp"
```

| Status | Meaning |
| --- | --- |
| 0 | Summary written, or (with `--check`) already current |
| 10 | `--check`: summary missing or out of date; run without `--check` |
| 20 | `App_Data/app.xml` or generated `AppCode` is missing; refresh the app |
| 21 | `--check`: Save State came before Generate Code, or a generator never ran; refresh, or write anyway |

The project root is the nearest folder with `.git`; use `--project <dir>` or `--out <file>` to override. In VS Code, the **App: summarize a 2sxc app** task asks for the folder.

## Optional extras

### Load the cheat sheet in every session of a 2sxc project

`core.md` (about 4k tokens) lists the signatures of the most-used types: RazorTyped, ITypedItem, ITyped, ITypedModel and ServiceKit16. By default the skill reads it only when needed. For a project where nearly every task is 2sxc code, you can have it loaded at session start instead. Add this line to that project's `CLAUDE.md`, using your docs path:

```markdown
@C:/src/2sxc-docs-4ai/out/2sxc-docs/core.md
```

Don't add it to your user-level `~/.claude/CLAUDE.md`. That would cost about 4k tokens in every project, including ones that have nothing to do with 2sxc.

To change which types are in the cheat sheet, edit `core.types` in `prune-rules.json` and rebuild.

### Agents without skills (Copilot, Cursor, …)

Claude Code and Codex get the skill from Step 5. For other agents, add this to the project's `AGENTS.md` (or the agent's instructions file), using your paths:

```markdown
## 2sxc
- Before writing code for a 2sxc app, run `dotnet run "C:/src/2sxc-docs-4ai/app-summary.cs" -- "<appFolder>" --check` and follow the STATUS it prints; then read `.ai/2sxc/<AppName>.md`.
- For 2sxc APIs, first read C:/src/2sxc-docs-4ai/out/2sxc-docs/core.md, then search that folder.
- Use only typed v20+ APIs; never AsDynamic, Razor12/14 or Dnn.* base classes. Never edit *.Generated.cs.
```

Then give the agent read access to that folder in its own settings.

### Cloud agents and other machines

They can't see your local files. Use a hosted copy over HTTP: point them at `https://<host>/llms.txt` (Accuraty's copy is at <https://2sxc-docs.accu4.ai/llms.txt>). To host your own, see [deploy/README.md](deploy/README.md).

## Troubleshooting

| Symptom | Fix |
| --- | --- |
| The agent doesn't use the docs or the app check | Run `dotnet run install-skill.cs -- --check`. If it says `missing` or `out of date`, run it without `--check`. Start a new session and mention "2sxc". |
| Claude Code asks before reading the docs or running `app-summary.cs` | Recheck the paths in Step 4. The `dotnet run` rules must match the skill's command exactly, quotes included; compare them with the `Run:` line in `~/.claude/skills/2sxc-docs/SKILL.md`. |
| Codex says the check "failed" or exited with 1 | Expected when the script printed `STATUS 10`, `20` or `21`: Codex reports any non-zero exit that way, and the agent acts on the `STATUS` line. If no `STATUS` line was printed, it's a real error (wrong app path, `dotnet` missing, build failure); read the error output. |
| `STATUS 20` although the folders are there | The app root must be the folder that holds `App_Data/app.xml` and `AppCode/` with `Data/*.Generated.cs`. Generated `.cs` files are often git-ignored, so a fresh clone has none; refresh and copy them down. |
| `STATUS 21` although you refreshed in the right order | The log's timestamps are read as the server's local time. If that's wrong for your server, say "use what's there" (or run without `--check`); the summary records the warning. |
| The summary seems wrong after a content-type change | Regenerate in the Admin UI and copy the folders down. The summary only reflects the local `App_Data` and `AppCode`. |
| Two apps in one project have the same folder name | That's handled: the second gets `.ai/2sxc/<AppName>-<hash>.md`. The first line of each file names its app folder. |

## Which way should agents read the docs?

| Option | Status | Speed | Tokens per answer |
| --- | --- | --- | --- |
| Local files + search (Setup steps 2–5) | **built in** | fastest (ms, no network) | low to medium |
| Read access without prompts (Step 4) | **built in**, one settings change | removes stops to ask | none |
| `core.md` cheat sheet (Steps 5–6, extras) | **built in**, generated each build | instant | about 4k once, often enough on its own |
| Per-app summary (`.ai/2sxc/<app>.md`) | **built in**, per app | instant | about 1–2k once per app |
| Hosted copy over HTTP (`deploy/`) | **built in**, optional | network round-trip per page | medium |
| Local MCP search server (ranked sections) | not built yet | ms | lowest |
| Embeddings / vector search | not planned | ms, plus a model | low, but rarely better here |

**Why local files win:** the whole output is about 2.7 MB, so search takes milliseconds. What makes an agent slow or expensive is how many files it opens and how much it reads. `core.md` answers many questions in one read, and grep sends the agent straight to the right file.

**What a search server would add:** an agent reading `ITypedItem.md` takes in about 4k tokens even when it needs one member. A local MCP server could return only the best-matching sections, likely saving several times the tokens on "how do I…" questions. It isn't built yet. If you'd use it, say so in a [GitHub issue](https://github.com/Accuraty/2sxc-docs-4ai/issues), or contribute it (see [README.md](README.md#fork-it-and-contribute)).
