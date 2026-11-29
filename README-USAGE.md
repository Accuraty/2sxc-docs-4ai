# Using the docs with your coding agents

This guide gets the optimized 2sxc docs into Claude Code (and other agents) on your own machine, so every project can use them. Do **Setup** once, in order. Then use **Keep it current** whenever the 2sxc docs change.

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

### Step 4: Let Claude Code read the docs without asking

Open your **user** settings file, `~/.claude/settings.json` (on Windows: `C:\Users\<you>\.claude\settings.json`). Merge in this `permissions` block, replacing both paths with your docs path:

```json
{
  "permissions": {
    "additionalDirectories": ["C:/src/2sxc-docs-4ai/out/2sxc-docs"],
    "allow": ["Read(//c/src/2sxc-docs-4ai/out/2sxc-docs/**)"]
  }
}
```

- `additionalDirectories` uses the normal path.
- The `Read(...)` rule starts with `//` followed by the path. On Windows, write the drive as `//c/` (lowercase, no colon). On macOS it looks like `//Users/you/src/...`.
- If the file already has a `permissions` block, add these entries to it instead of making a second one.

This also covers searching (Grep/Glob), so agents never stop to ask before reading the docs.

### Step 5: Install the skill

The skill tells Claude Code where the docs are, what to read first, and to avoid legacy APIs. Claude Code loads it only when a task involves 2sxc, so it costs nothing in other projects.

Windows (PowerShell, in the `2sxc-docs-4ai` folder):

```powershell
$docs = (Resolve-Path out/2sxc-docs).Path -replace '\\','/'
New-Item -ItemType Directory -Force "$HOME/.claude/skills/2sxc-docs" | Out-Null
(Get-Content skill/2sxc-docs/SKILL.md -Raw) -replace 'DOCS_ROOT', $docs | Set-Content "$HOME/.claude/skills/2sxc-docs/SKILL.md"
```

macOS/Linux:

```bash
mkdir -p ~/.claude/skills/2sxc-docs
sed "s#DOCS_ROOT#$(realpath out/2sxc-docs)#g" skill/2sxc-docs/SKILL.md > ~/.claude/skills/2sxc-docs/SKILL.md
```

### Step 6: Check that it works

Restart Claude Code, open **any** 2sxc project, and ask:

> Using the 2sxc docs, what are the parameters of ITypedItem.Picture?

You should see it:

1. Read `core.md` from your docs path without asking for permission.
2. Open `api/dotnet/ToSic.Sxc.Data.ITypedItem.md` for the details.
3. Answer with the typed API only, with no `AsDynamic` and no `Razor14`.

If it asks for permission, recheck the paths in Step 4. If it doesn't use the docs at all, recheck Step 5 and mention "2sxc" in your question.

## Keep it current

When 2sxc publishes doc changes (or once a week):

```powershell
cd 2sxc-docs-4ai
dotnet run build-docs.cs
```

That's all. The path stays the same, so the settings and skill keep working. `out/2sxc-docs/manifest.json` shows which upstream commit you have.

In VS Code, open `2sxc-docs-4ai.code-workspace` and press `Ctrl+Shift+B` for the same thing.

## Optional extras

### Load the cheat sheet in every session of a 2sxc project

`core.md` (about 4k tokens) lists the signatures of the most-used types: RazorTyped, ITypedItem, ITyped, ITypedModel and ServiceKit16. By default the skill reads it only when needed. For a project where nearly every task is 2sxc code, you can have it loaded at session start instead. Add this line to that project's `CLAUDE.md`, using your docs path:

```markdown
@C:/src/2sxc-docs-4ai/out/2sxc-docs/core.md
```

Don't add it to your user-level `~/.claude/CLAUDE.md`. That would cost about 4k tokens in every project, including ones that have nothing to do with 2sxc.

To change which types are in the cheat sheet, edit `core.types` in `prune-rules.json` and rebuild.

### Other agents (Codex, Copilot, Cursor, …)

Add this to the project's `AGENTS.md` (or the agent's instructions file), using your docs path:

```markdown
## 2sxc docs
For 2sxc questions, first read C:/src/2sxc-docs-4ai/out/2sxc-docs/core.md, then grep that folder.
Use only typed v20+ APIs; never AsDynamic, Razor12/14 or Dnn.* base classes.
```

Then give the agent read access to that folder in its own settings.

### Cloud agents and other machines

They can't see your local files. Use a hosted copy over HTTP: point them at `https://<host>/llms.txt` (Accuraty's copy is at <https://2sxc-docs.accu4.ai/llms.txt>). To host your own, see [deploy/README.md](deploy/README.md).

## Which way should agents read the docs?

| Option | Status | Speed | Tokens per answer |
| --- | --- | --- | --- |
| Local files + search (Setup steps 2–5) | **built in** | fastest (ms, no network) | low to medium |
| Read access without prompts (Step 4) | **built in**, one settings change | removes stops to ask | none |
| `core.md` cheat sheet (Steps 5–6, extras) | **built in**, generated each build | instant | about 4k once, often enough on its own |
| Hosted copy over HTTP (`deploy/`) | **built in**, optional | network round-trip per page | medium |
| Local MCP search server (ranked sections) | not built yet | ms | lowest |
| Embeddings / vector search | not planned | ms, plus a model | low, but rarely better here |

**Why local files win:** the whole output is about 2.7 MB, so search takes milliseconds. What makes an agent slow or expensive is how many files it opens and how much it reads. `core.md` answers many questions in one read, and grep sends the agent straight to the right file.

**What a search server would add:** an agent reading `ITypedItem.md` takes in about 4k tokens even when it needs one member. A local MCP server could return only the best-matching sections, likely saving several times the tokens on "how do I…" questions. It isn't built yet. If you'd use it, say so in a [GitHub issue](https://github.com/Accuraty/2sxc-docs-4ai/issues), or contribute it (see [README.md](README.md#fork-it-and-contribute)).
