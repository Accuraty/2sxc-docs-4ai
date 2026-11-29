// Deploys ../out/2sxc-docs to Cloudflare Workers using settings from deploy/.env (or the environment).
//   node deploy.mjs              deploy
//   node deploy.mjs --dry-run    build + validate, upload nothing
//   node deploy.mjs --whoami     check which Cloudflare account the token reaches
import { spawnSync } from "node:child_process";
import { existsSync, readFileSync } from "node:fs";
import { dirname, join, resolve } from "node:path";
import { fileURLToPath } from "node:url";

const here = dirname(fileURLToPath(import.meta.url));
const envFile = join(here, ".env");
if (existsSync(envFile)) process.loadEnvFile(envFile);

const fail = (msg) => { console.error(`\n✖ ${msg}\n`); process.exit(1); };
const args = process.argv.slice(2);
const wrangler = (a) => spawnSync("npx", ["wrangler", ...a], { stdio: "inherit", cwd: here, shell: process.platform === "win32" }).status ?? 1;

if (!existsSync(join(here, "node_modules", "wrangler"))) fail("Run `npm install` in the deploy folder first.");
if (args.includes("--whoami")) process.exit(wrangler(["whoami"]));

const out = resolve(here, "../out/2sxc-docs");
if (!existsSync(join(out, "manifest.json"))) fail("No build output. Run `dotnet run build-docs.cs` in the repo root first.");
const m = JSON.parse(readFileSync(join(out, "manifest.json"), "utf8"));

const name = process.env.WORKER_NAME || "2sxc-docs-4ai";
const domain = (process.env.DOCS_DOMAIN || "").trim();
const a = ["deploy", "--name", name];
if (domain) a.push("--domain", domain);
a.push(...args);

console.log(`Deploying ${m.guidePages} guides + ${m.apiTypes} API types (2sic/2sxc-docs@${m.commit.slice(0, 10)}, ${m.generator})`);
console.log(`  worker: ${name}${domain ? `   domain: https://${domain}` : "   (no DOCS_DOMAIN: workers.dev only)"}`);
process.exit(wrangler(a));
