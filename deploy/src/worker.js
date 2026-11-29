// 2sxc-docs-4ai Worker: serves the generated docs (static assets) with content negotiation.
//   Agents/tools  -> raw Markdown (Accept: text/markdown, or ?raw)
//   Browsers      -> server-rendered HTML (Accept: text/html)
import { marked } from "marked";

const esc = (s) => String(s).replace(/[&<>"']/g, (c) => ({ "&": "&amp;", "<": "&lt;", ">": "&gt;", '"': "&quot;", "'": "&#39;" })[c]);
const slug = (s) => s.toLowerCase().replace(/<[^>]+>/g, "").replace(/[^\w\- ]+/g, "").trim().replace(/\s+/g, "-");

marked.use({
  gfm: true,
  renderer: {
    // Never pass raw HTML from the docs through to the page.
    html(token) { return esc(token.text ?? token.raw ?? ""); },
    // Heading ids so "#anchor" links work.
    heading(token) {
      const inner = this.parser.parseInline(token.tokens);
      return `<h${token.depth} id="${slug(token.text)}">${inner}</h${token.depth}>\n`;
    },
  },
});

let manifestCache;
async function manifest(env, origin) {
  if (manifestCache !== undefined) return manifestCache;
  try {
    const r = await env.ASSETS.fetch(new URL("/manifest.json", origin));
    manifestCache = r.ok ? await r.json() : null;
  } catch { manifestCache = null; }
  return manifestCache;
}

function wantsHtml(req, url) {
  if (url.searchParams.has("raw")) return false;
  if (url.searchParams.has("html")) return true;
  const accept = req.headers.get("accept") || "";
  if (/text\/(markdown|plain)/.test(accept) && !/text\/html/.test(accept.split(",")[0])) return false;
  return accept.includes("text/html");
}

function baseHeaders(env, extra = {}) {
  const h = new Headers({ "cache-control": "public, max-age=300", "x-content-type-options": "nosniff", ...extra });
  if (env.NOINDEX === "true") h.set("x-robots-tag", "noindex");
  return h;
}

function page(env, { title, body, path, m }) {
  const crumbs = path.split("/").filter(Boolean);
  const nav = [`<a href="/">home</a>`, ...crumbs.slice(0, -1).map((c, i) => `<a href="/${crumbs.slice(0, i + 1).join("/")}/">${esc(c)}</a>`)].join(" / ");
  const src = m ? `source <a href="https://github.com/2sic/2sxc-docs/tree/${esc(m.commit)}">2sic/2sxc-docs@${esc(m.commit.slice(0, 10))}</a> (${esc(m.commitDate.slice(0, 10))}) · built by ${esc(m.generator || "2sxc-docs-4ai")}` : "";
  return `<!doctype html><html lang="en"><head><meta charset="utf-8"><meta name="viewport" content="width=device-width,initial-scale=1">
<title>${esc(title)} · ${esc(env.SITE_TITLE)}</title>
<link rel="alternate" type="text/markdown" href="${esc(path)}?raw">
<style>
:root{--bg:#fff;--fg:#1f2328;--muted:#59636e;--line:#d1d9e0;--code:#f6f8fa;--link:#0969da}
@media (prefers-color-scheme:dark){:root{--bg:#0d1117;--fg:#e6edf3;--muted:#9198a1;--line:#3d444d;--code:#151b23;--link:#4493f8}}
*{box-sizing:border-box}body{margin:0;background:var(--bg);color:var(--fg);font:16px/1.6 system-ui,-apple-system,"Segoe UI",sans-serif}
header,main,footer{max-width:900px;margin:0 auto;padding:0 16px}
header{display:flex;flex-wrap:wrap;gap:8px 16px;justify-content:space-between;padding-top:14px;padding-bottom:10px;border-bottom:1px solid var(--line);font-size:14px;color:var(--muted)}
header strong a{color:var(--fg)}a{color:var(--link);text-decoration:none}a:hover{text-decoration:underline}
main{padding-top:8px;padding-bottom:40px;overflow-wrap:anywhere}
h1,h2,h3{line-height:1.25;margin:1.6em 0 .6em}h1{font-size:1.9em}h2{font-size:1.4em;border-bottom:1px solid var(--line);padding-bottom:.2em}h3{font-size:1.15em}
code{font:13.5px/1.5 ui-monospace,"Cascadia Code",Consolas,monospace;background:var(--code);padding:.15em .35em;border-radius:5px}
pre{background:var(--code);padding:12px 14px;border-radius:8px;overflow-x:auto}pre code{padding:0;background:none}
blockquote{margin:1em 0;padding:.2em 1em;border-left:4px solid var(--line);color:var(--muted)}
table{border-collapse:collapse;display:block;overflow-x:auto}th,td{border:1px solid var(--line);padding:6px 10px;text-align:left}
footer{padding-bottom:24px;font-size:13px;color:var(--muted);border-top:1px solid var(--line);padding-top:12px}
</style></head><body>
<header><span><strong><a href="/">${esc(env.SITE_TITLE)}</a></strong> · ${nav}</span><a href="${esc(path)}?raw">raw markdown</a></header>
<main>${body}</main>
<footer>Unofficial, pruned for 2sxc v20+. Content by 2sic and the 2sxc community · official docs at <a href="https://docs.2sxc.org">docs.2sxc.org</a><br>${src}</footer>
</body></html>`;
}

export default {
  async fetch(req, env) {
    const url = new URL(req.url);
    if (req.method !== "GET" && req.method !== "HEAD") return new Response("Method not allowed", { status: 405 });

    let path = decodeURIComponent(url.pathname);
    if (path === "/") path = "/INDEX.md";
    else if (path.endsWith("/")) path += "_index.md";          // folder -> its area index
    else if (!/\.(md|txt|json)$/i.test(path)) path += ".md";   // API names contain dots, so only real extensions count

    const asset = await env.ASSETS.fetch(new URL(path, url.origin));
    if (asset.status === 404) {
      const html = wantsHtml(req, url);
      return new Response(html ? page(env, { title: "Not found", body: `<h1>Not found</h1><p><code>${esc(path)}</code> doesn't exist. Start at the <a href="/">index</a>.</p>`, path }) : `Not found: ${path}\n`,
        { status: 404, headers: baseHeaders(env, { "content-type": html ? "text/html; charset=utf-8" : "text/plain; charset=utf-8" }) });
    }
    if (!asset.ok || !path.endsWith(".md")) {
      const h = baseHeaders(env);
      asset.headers.forEach((v, k) => { if (!h.has(k)) h.set(k, v); });
      if (path.endsWith(".txt")) h.set("content-type", "text/plain; charset=utf-8");
      return new Response(asset.body, { status: asset.status, headers: h });
    }

    const md = await asset.text();
    const link = `<${path}?raw>; rel="alternate"; type="text/markdown"`;
    if (!wantsHtml(req, url))
      return new Response(md, { headers: baseHeaders(env, { "content-type": "text/markdown; charset=utf-8", vary: "accept", link }) });

    const clean = md.replace(/^<!--[\s\S]*?-->\s*/, "");
    const title = (clean.match(/^#\s+(.+)$/m) || [, path])[1];
    const body = marked.parse(clean);
    return new Response(page(env, { title, body, path, m: await manifest(env, url.origin) }), {
      headers: baseHeaders(env, {
        "content-type": "text/html; charset=utf-8", vary: "accept", link,
        "content-security-policy": "default-src 'none'; style-src 'unsafe-inline'; img-src 'self' https: data:; base-uri 'none'; form-action 'none'; frame-ancestors 'none'",
      }),
    });
  },
};
