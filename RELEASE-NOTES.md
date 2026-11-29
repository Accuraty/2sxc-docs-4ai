# Release notes

This project uses [Semantic Versioning](https://semver.org). The version is set in `build-docs.cs` (`Tool.Version`) and written to each build's `manifest.json` and `INDEX.md`.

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
