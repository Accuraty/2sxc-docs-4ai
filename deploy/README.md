# Optional: deploy to Cloudflare Workers

The tool works fine locally. This step is only for when you want the docs at a URL that agents (and people) can reach from anywhere.

The Worker serves the build output (`../out/2sxc-docs`) as static assets and picks the format per request:

| Request | Response |
| --- | --- |
| `Accept: text/markdown`, `?raw`, or most non-browser clients | the Markdown file as-is (`text/markdown`) |
| a browser (`Accept: text/html`) | the same page rendered to HTML on the server (light/dark, no scripts, strict CSP) |
| `/` | `INDEX.md` |
| `/guides/net-code/` | that area's `_index.md` |
| `/api/dotnet/ToSic.Sxc.Data.ITypedItem` | `.md` is optional |
| `/llms.txt`, `/manifest.json` | the entry point for agents, and build info |

Every response has `X-Robots-Tag: noindex` (set `NOINDEX` in `wrangler.jsonc`), so search engines don't index it as a copy of the official docs.

> **Before you publish:** the docs content belongs to 2sic, and [2sic/2sxc-docs](https://github.com/2sic/2sxc-docs) has no published license. Get 2sic's OK before you serve it publicly, or keep your deployment private (for example with [Cloudflare Access](https://developers.cloudflare.com/cloudflare-one/applications/)).

## Requirements

- Node.js 20.12+ (for `process.loadEnvFile`)
- A Cloudflare account. For a custom domain, its zone (DNS) must be active in the same account.
- A build: run `dotnet run build-docs.cs` in the repo root first.

## 1. Create an API token

In Cloudflare, go to **My Profile → API Tokens → Create Token** and pick the **Edit Cloudflare Workers** template:

- **Account Resources:** your account
- **Zone Resources:** the zone for your domain (for example `example.com`)
- Add the permission **Zone → DNS → Edit**. Attaching a custom domain creates its DNS record.

Leave out the zone permissions if you only use `*.workers.dev`.

## 2. Configure

```powershell
cd deploy
npm install
copy .env.example .env     # macOS/Linux: cp .env.example .env
```

Fill in `deploy/.env`. It's git-ignored, so the token never gets committed.

| Variable | Meaning |
| --- | --- |
| `CLOUDFLARE_API_TOKEN` | the token from step 1 |
| `CLOUDFLARE_ACCOUNT_ID` | needed when the token can reach more than one account |
| `DOCS_DOMAIN` | for example `docs-ai.example.com`. Leave empty for `*.workers.dev` only. |
| `WORKER_NAME` | Worker name, default `2sxc-docs-4ai` |

## 3. Deploy

```powershell
npm run whoami       # check that the token reaches the right account
npm run deploy:dry   # bundle and validate, upload nothing
npm run deploy       # upload; the custom domain and certificate are set up automatically
```

The first time a custom domain is attached, its certificate can take a few minutes. After that, every update is just:

```powershell
dotnet run build-docs.cs           # in the repo root
cd deploy; npm run deploy
```

## Try it locally

```powershell
cd deploy
npm run dev          # http://localhost:8787
```

## Customize

- `wrangler.jsonc`: `SITE_TITLE`, `NOINDEX`, `compatibility_date`.
- `src/worker.js`: the routing, the HTML template and its CSS. Raw HTML in the docs is always escaped.
