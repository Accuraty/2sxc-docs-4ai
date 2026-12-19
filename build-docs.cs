#!/usr/bin/env dotnet
// 2sxc-docs-4ai - https://github.com/Accuraty/2sxc-docs-4ai - MIT License
// Builds a pruned, token-lean Markdown copy of the 2sxc docs (https://github.com/2sic/2sxc-docs)
// for AI agents. Run:   dotnet run build-docs.cs [-- --no-fetch] [--config path] [--out path] [--dump page]
#:package AngleSharp@1.11.0
#:property PublishAot=false
#:property Nullable=enable

using System.Diagnostics;
using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using AngleSharp.Dom;
using AngleSharp.Html.Parser;

var scriptDir = AppContext.GetData("EntryPointFileDirectoryPath") as string ?? Environment.CurrentDirectory;
string? Arg(string name) { var i = Array.IndexOf(args, name); return i >= 0 && i + 1 < args.Length ? args[i + 1] : null; }
bool Flag(string name) => args.Contains(name);

var configPath = Path.GetFullPath(Arg("--config") ?? Path.Combine(scriptDir, "prune-rules.json"));
var cfg = JsonSerializer.Deserialize<Config>(File.ReadAllText(configPath), new JsonSerializerOptions
{
    PropertyNameCaseInsensitive = true, ReadCommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true,
}) ?? throw new Exception("Empty config");

string Abs(string p) => Path.GetFullPath(Path.IsPathRooted(p) ? p : Path.Combine(scriptDir, p));
var src = Abs(cfg.SourceDir);
var outDir = Abs(Arg("--out") ?? cfg.OutputDir);

var sw = Stopwatch.StartNew();
if (!Flag("--no-fetch")) Git.Sync(cfg, src);
var commit = Git.Run(src, "rev-parse HEAD").Trim();
var commitDate = Git.Run(src, "log -1 --format=%cI").Trim();
Console.WriteLine($"2sxc-docs-4ai v{Tool.Version}");
Console.WriteLine($"Source {src} @ {commit[..10]} ({commitDate})");

// Output folder is fully regenerated; refuse to wipe anything that isn't ours.
if (Directory.Exists(outDir))
{
    if (Directory.EnumerateFileSystemEntries(outDir).Any() && !File.Exists(Path.Combine(outDir, "manifest.json")))
        throw new Exception($"{outDir} exists, is not empty and has no manifest.json - refusing to delete it.");
    // Empty it (rather than deleting folders outright, which may be open in an editor/shell).
    static void Clear(string dir)
    {
        foreach (var f in Directory.EnumerateFiles(dir)) File.Delete(f);
        foreach (var d in Directory.EnumerateDirectories(dir))
        {
            Clear(d);
            try { Directory.Delete(d); } catch (IOException) { /* locked folder: left empty */ }
        }
    }
    Clear(outDir);
}
Directory.CreateDirectory(outDir);

var report = new Report();
VersionNotes.Min = cfg.DropVersionNotesBelow;
GuideBuilder.DumpRel = Arg("--dump");
var links = new LinkRegistry();

// ---- Pass 1: parse everything, decide what's kept, register link targets ----
var guides = new GuideBuilder(cfg.Guides, src, links, report);
guides.Load();
var apis = cfg.Api.Sets.Select(s => new ApiBuilder(cfg.Api, s, src, links, report)).ToList();
foreach (var a in apis) a.Load();
guides.ApplyLegacyPageDrops();   // must happen before link resolution

// ---- Pass 2: render with resolved links ----
var guideFiles = guides.Write(outDir);
var apiFiles = apis.SelectMany(a => a.Write(outDir)).ToList();

// ---- Core cheat sheet (small, meant to be loaded up-front) ----
var coreTokens = Core.Write(outDir, cfg.Core, apis, commit);

// ---- Indexes, manifest, report ----
Indexes.Write(outDir, guideFiles, apis, commit, commitDate);
var outTokens = Directory.EnumerateFiles(outDir, "*.md", SearchOption.AllDirectories).Sum(f => Tok.Estimate(File.ReadAllText(f)));
// Report lives next to (not inside) the output so agents never grep it.
var reportPath = Path.Combine(Path.GetDirectoryName(outDir)!, Path.GetFileName(outDir) + ".build-report.md");
report.Write(reportPath, outTokens);
File.WriteAllText(Path.Combine(outDir, "manifest.json"), JsonSerializer.Serialize(new
{
    generator = $"2sxc-docs-4ai {Tool.Version}",
    source = cfg.Repo, branch = cfg.Branch, commit, commitDate, builtUtc = DateTime.UtcNow.ToString("O"),
    rulesSha256 = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(File.ReadAllBytes(configPath)))[..16],
    guidePages = guideFiles.Count, apiTypes = apiFiles.Count,
    estTokensIn = report.TokensIn, estTokensOut = outTokens,
}, new JsonSerializerOptions { WriteIndented = true }));

Console.WriteLine($"Guides kept {guideFiles.Count}, dropped {report.DroppedPages.Count}; API types kept {apiFiles.Count}, dropped {report.DroppedTypes.Count}");
Console.WriteLine($"~Tokens {report.TokensIn:N0} -> {outTokens:N0} ({(1 - outTokens / (double)Math.Max(1, report.TokensIn)):P0} smaller)  in {sw.Elapsed.TotalSeconds:F1}s");
if (coreTokens > 0) Console.WriteLine($"Core cheat sheet: {cfg.Core.File} ~{coreTokens:N0} tokens");
Console.WriteLine($"Output: {outDir}");
return 0;

// =====================================================================================
// Config
// =====================================================================================
static class Tool
{
    // SemVer. Bump with each release and add an entry to RELEASE-NOTES.md.
    public const string Version = "0.10.0";
}

class Config
{
    public string Repo { get; set; } = "https://github.com/2sic/2sxc-docs.git";
    public string Branch { get; set; } = "main";
    public string SourceDir { get; set; } = ".cache/2sxc-docs";
    public string OutputDir { get; set; } = "out/2sxc-docs";
    public string[] SparsePaths { get; set; } = ["docs-src", "docs/api"];
    public int DropVersionNotesBelow { get; set; } = 20;
    public GuideRules Guides { get; set; } = new();
    public ApiRules Api { get; set; } = new();
    public CoreRules Core { get; set; } = new();
}
class CoreRules
{
    public string File { get; set; } = "core.md";
    public string[] Types { get; set; } = [];
    public int MaxSummaryChars { get; set; } = 90;
}
class GuideRules
{
    public string Root { get; set; } = "docs-src/pages";
    public string TildeRoot { get; set; } = "docs-src";
    public string[] ExcludePaths { get; set; } = [];
    public VersionedPath[] VersionedPaths { get; set; } = [];
    public string[] PreserveLegacyCodePaths { get; set; } = [];
    public string[] DropSectionHeadings { get; set; } = [];
    public string[] DropLines { get; set; } = [];
    public string[] DropIncludeTitles { get; set; } = [];
    public string[] LegacyCodePatterns { get; set; } = [];
    public string[] LegacyPagePatterns { get; set; } = [];
    public string[] ModernPagePatterns { get; set; } = [];
    public int DropPageLegacyThreshold { get; set; } = 3;
    public int MinBodyChars { get; set; } = 60;
}
class VersionedPath { public string Pattern { get; set; } = ""; public int MinVersion { get; set; } }
class ApiRules
{
    public ApiSet[] Sets { get; set; } = [];
    public string[] DropTypeAttributes { get; set; } = [];
    public string[] DropMemberAttributes { get; set; } = [];
    public string[] WipAttributes { get; set; } = [];
    public string[] ExcludeTypes { get; set; } = [];
    public bool IncludeExtensionMethods { get; set; } = true;
}
class ApiSet { public string Name { get; set; } = ""; public string HtmlDir { get; set; } = ""; public string OutDir { get; set; } = ""; }

static class Rx
{
    const RegexOptions O = RegexOptions.IgnoreCase | RegexOptions.CultureInvariant;
    public static Regex[] All(IEnumerable<string> p) => p.Select(x => new Regex(x, O)).ToArray();
    public static bool Any(this Regex[] r, string s) => r.Any(x => x.IsMatch(s));
    public static string? First(this Regex[] r, string s) => r.FirstOrDefault(x => x.IsMatch(s))?.ToString();
}

// =====================================================================================
// Git
// =====================================================================================
static class Git
{
    public static void Sync(Config cfg, string dir)
    {
        if (!Directory.Exists(Path.Combine(dir, ".git")))
        {
            Console.WriteLine($"Cloning {cfg.Repo} (sparse, shallow) ...");
            Directory.CreateDirectory(Path.GetDirectoryName(dir)!);
            Run(null, $"clone --depth 1 --filter=blob:none --sparse --branch {cfg.Branch} {cfg.Repo} \"{dir}\"");
            Run(dir, "sparse-checkout set " + string.Join(' ', cfg.SparsePaths.Select(p => $"\"{p}\"")));
        }
        else
        {
            // The cache folder is a disposable mirror: always force it to the latest remote commit.
            Console.WriteLine("Updating source mirror ...");
            Run(dir, $"fetch --depth 1 origin {cfg.Branch}");
            Run(dir, "reset --hard FETCH_HEAD");
        }
    }

    public static string Run(string? cwd, string arguments)
    {
        var psi = new ProcessStartInfo("git", arguments)
        { RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false };
        if (cwd != null) psi.WorkingDirectory = cwd;
        using var p = Process.Start(psi)!;
        var stdout = p.StandardOutput.ReadToEndAsync();
        var stderr = p.StandardError.ReadToEndAsync();
        p.WaitForExit();
        if (p.ExitCode != 0) throw new Exception($"git {arguments} failed: {stderr.Result}");
        return stdout.Result;
    }
}

// =====================================================================================
// Shared helpers
// =====================================================================================
static class Tok
{
    // Rough: ~4 chars per token for English+code. Good enough to compare before/after.
    public static int Estimate(string s) => (s.Length + 3) / 4;
}

static class Md
{
    static readonly Regex Fence = new(@"^(?<i>[ \t]*)(?<f>`{3,}|~{3,})(?<info>.*)$");

    /// <summary>Splits markdown into (isCode, text) chunks; fenced blocks keep their fences.</summary>
    public static List<(bool Code, string Text)> Split(string md)
    {
        var res = new List<(bool, string)>();
        var sb = new StringBuilder();
        string? open = null;
        foreach (var line in md.Split('\n'))
        {
            var m = Fence.Match(line);
            if (open == null && m.Success)
            {
                if (sb.Length > 0) { res.Add((false, sb.ToString())); sb.Clear(); }
                open = m.Groups["f"].Value;
                sb.Append(line).Append('\n');
            }
            else if (open != null && m.Success && m.Groups["f"].Value.StartsWith(open[0]) && m.Groups["f"].Length >= open.Length && m.Groups["info"].Value.Trim() == "")
            {
                sb.Append(line).Append('\n');
                res.Add((true, sb.ToString())); sb.Clear(); open = null;
            }
            else sb.Append(line).Append('\n');
        }
        if (sb.Length > 0) res.Add((open != null, sb.ToString()));
        return res;
    }

    public static string Join(IEnumerable<(bool Code, string Text)> parts) => string.Concat(parts.Select(p => p.Text)).TrimEnd('\n') + "\n";

    /// <summary>Applies f to prose only: fenced blocks and inline `code` are protected.</summary>
    public static string MapProse(string md, Func<string, string> f) =>
        Join(Split(md).Select(p => p.Code ? p : (false, MapOutsideInlineCode(p.Text, f))));

    // Inline code never spans a blank line, so one stray backtick can't shield a whole page.
    static readonly Regex InlineCode = new(@"(`+)(?:[^\n]|\n(?![ \t]*\n))*?(?<!`)\1(?!`)");
    static string MapOutsideInlineCode(string text, Func<string, string> f)
    {
        var saved = new List<string>();
        var masked = InlineCode.Replace(text, m => { saved.Add(m.Value); return $"\u0001{saved.Count - 1}\u0002"; });
        var mapped = f(masked);
        return Regex.Replace(mapped, "\u0001(\\d+)\u0002", m => saved[int.Parse(m.Groups[1].Value)]);
    }

    public static string StripFrontMatter(string md, out Dictionary<string, string> fm)
    {
        fm = new(StringComparer.OrdinalIgnoreCase);
        md = md.Replace("\r\n", "\n").TrimStart('﻿');
        if (!md.StartsWith("---\n")) return md;
        var end = md.IndexOf("\n---", 4, StringComparison.Ordinal);
        if (end < 0) return md;
        foreach (var l in md[4..end].Split('\n'))
        {
            var i = l.IndexOf(':');
            if (i > 0) fm[l[..i].Trim()] = l[(i + 1)..].Trim().Trim('"', '\'');
        }
        var after = md.IndexOf('\n', end + 1);
        return after < 0 ? "" : md[(after + 1)..];
    }

    public static string Tidy(string md)
    {
        md = Regex.Replace(md, @"[ \t]+\n", "\n");
        md = Regex.Replace(md, @"\n{3,}", "\n\n");
        return md.Trim('\n') + "\n";
    }

    /// <summary>Plain-text summary: first prose paragraph, first sentence, capped.</summary>
    public static string Summary(string md, int max = 140)
    {
        foreach (var (code, text) in Split(md))
        {
            if (code) continue;
            foreach (var raw in text.Split('\n'))
            {
                var l = raw.Trim();
                if (l.Length < 12 || l.StartsWith('#') || l.StartsWith('|') || l.StartsWith('<') || l.StartsWith("**Keywords")) continue;
                l = Regex.Replace(l, @"^(>\s*)+(\*\*\w+:\*\*\s*)?", "");
                l = Regex.Replace(l, @"^([-*+]|\d+\.)\s+", "");
                l = Regex.Replace(l, @"\[([^\]]*)\]\([^)]*\)", "$1").Replace("**", "").Replace("`", "");
                if (l.Length < 12) continue;
                var dot = Regex.Match(l, @"^.{20,}?[.!?](\s|$)");
                if (dot.Success) l = dot.Value.Trim();
                return l.Length > max ? l[..(max - 1)].TrimEnd() + "…" : l;
            }
        }
        return "";
    }

    public static string Title(string md) =>
        Regex.Match(md, @"^#\s+(.+)$", RegexOptions.Multiline) is { Success: true } m ? m.Groups[1].Value.Trim() : "";
}

/// <summary>Removes "new in v16" style notes for versions below <see cref="Min"/> (keeps v20+ notes, which matter).</summary>
static class VersionNotes
{
    public static int Min = 20;
    const string Ver = @"(?:2sxc\s+v?|v)(?<v>\d{1,2})(?:\.\d+)*|(?<v>\d{1,2})\.\d{1,2}(?:\.\d+)?";
    const string Verb = @"(?:new|added|introduced|created|released|available|enhanced|extended|improved|changed|moved|since)";
    static readonly Regex Paren = new($@"\s*\(\s*(?:{Verb}\s+)?(?:in\s+|with\s+|since\s+)?(?:{Ver})(?:\s*LTS)?\s*\)", RegexOptions.IgnoreCase);
    static readonly Regex Inline = new($@"\b{Verb}\s+(?:in\s+|with\s+|since\s+|as\s+of\s+)?(?:{Ver})(?:\s*LTS)?\b[.,;]?\s*", RegexOptions.IgnoreCase);
    static readonly Regex Leftover = new(@"^\s*(?:(?:[-*]|\d+\.)\s*)?(?:\*\*)?(?:History|Remarks|Note)?:?(?:\*\*)?\s*[,;.]?\s*$", RegexOptions.IgnoreCase);

    static string Old(Match m, string keep) => int.TryParse(m.Groups["v"].Value, out var v) && v < Min ? keep : m.Value;

    static readonly Regex HistoryLabel = new(@"^\s*(\*\*)?History:?(\*\*)?\s*$", RegexOptions.IgnoreCase);
    static readonly Regex ListItem = new(@"^\s*([-*+]|\d+\.)\s+(?<t>.*)$");

    public static string Strip(string md) => Md.MapProse(md, s =>
    {
        var lines = s.Split('\n');
        var res = new List<string>(lines.Length);
        bool inHistory = false;
        foreach (var line in lines)
        {
            // A bare "History" label followed by a list (common in API remarks): drop label and list.
            if (HistoryLabel.IsMatch(line)) { inHistory = true; continue; }
            if (inHistory)
            {
                if (line.Trim() == "" || ListItem.IsMatch(line) || line.StartsWith("  ")) continue;
                inHistory = false;
            }
            var l = Paren.Replace(line, m => Old(m, ""));
            l = Inline.Replace(l, m => Old(m, ""));
            if (l != line && Leftover.IsMatch(l)) continue;      // the line was nothing but an old version note
            if (l != line && ListItem.Match(l) is { Success: true } li && li.Groups["t"].Value.Trim().Length < 30) continue; // stub left
            if (l != line) l = Regex.Replace(l, @"(:\s*)([a-z])", m => m.Groups[1].Value + char.ToUpper(m.Groups[2].Value[0]));
            res.Add(l);
        }
        return string.Join('\n', res);
    });
}

static class Paths
{
    public static string Norm(string p) => p.Replace('\\', '/');
    public static string Rel(string fromFile, string toFile)
    {
        var r = Norm(Path.GetRelativePath(Path.GetDirectoryName(fromFile)!, toFile));
        return r.Replace(" ", "%20");
    }
}

/// <summary>All link targets: guide pages (by uid and by source path) and API types (by uid and by html file).</summary>
class LinkRegistry
{
    public record Target(string OutPath, string Title, bool Kept);
    readonly Dictionary<string, Target> _byUid = new(StringComparer.OrdinalIgnoreCase);
    readonly Dictionary<string, Target> _byPath = new(StringComparer.OrdinalIgnoreCase); // key: normalized source path / site path

    public void AddUid(string uid, Target t) => _byUid[uid] = t;
    public void AddPath(string key, Target t) => _byPath[Paths.Norm(key)] = t;
    public void SetKept(Target old, bool kept)
    {
        foreach (var k in _byUid.Where(kv => kv.Value == old).Select(kv => kv.Key).ToList()) _byUid[k] = old with { Kept = kept };
        foreach (var k in _byPath.Where(kv => kv.Value == old).Select(kv => kv.Key).ToList()) _byPath[k] = old with { Kept = kept };
    }

    /// <summary>Looks up a uid; for member uids (Type.Member(args)) falls back to the declaring type.</summary>
    readonly Dictionary<string, string> _alias = new(StringComparer.OrdinalIgnoreCase);
    /// <summary>"Moved to" stub pages: their uid forwards to the new location.</summary>
    public void AddAlias(string uid, string target) => _alias[uid] = target;

    public Target? Uid(string uid) => Uid(uid, 0);
    Target? Uid(string uid, int depth)
    {
        uid = WebUtility.UrlDecode(uid).Trim();
        var q = uid.IndexOfAny(['?', '#']); if (q >= 0) uid = uid[..q];
        if (depth < 5 && _alias.TryGetValue(uid, out var fwd) && Uid(fwd, depth + 1) is { } ft) return ft;
        if (_byUid.TryGetValue(uid, out var t)) return t;
        var p = uid.IndexOf('('); if (p > 0) uid = uid[..p];
        uid = uid.TrimEnd('*');
        while (uid.Contains('.'))
        {
            if (_byUid.TryGetValue(uid, out t)) return t;
            uid = uid[..uid.LastIndexOf('.')];
        }
        return null;
    }
    public Target? Path_(string key) => _byPath.TryGetValue(Paths.Norm(key), out var t) ? t : null;
}

class Report
{
    public int TokensIn;
    public List<(string Path, string Reason)> DroppedPages = [];
    public List<(string Uid, string Reason)> DroppedTypes = [];
    public Dictionary<string, int> DroppedCodeBlocks = [];
    public Dictionary<string, int> DroppedSections = [];
    public Dictionary<string, int> DroppedMembers = [];

    public void Write(string outDir, int tokensOut)
    {
        var sb = new StringBuilder();
        sb.AppendLine("# Build report (not for agents)").AppendLine();
        sb.AppendLine($"Estimated tokens: {TokensIn:N0} in → {tokensOut:N0} out.").AppendLine();
        void Section<T>(string title, IEnumerable<T> rows, Func<T, string> fmt)
        {
            var list = rows.ToList();
            sb.AppendLine($"## {title} ({list.Count})").AppendLine();
            foreach (var r in list) sb.AppendLine("- " + fmt(r));
            sb.AppendLine();
        }
        Section("Dropped pages", DroppedPages.OrderBy(x => x.Path), x => $"`{x.Path}` — {x.Reason}");
        Section("Dropped API types", DroppedTypes.OrderBy(x => x.Uid), x => $"`{x.Uid}` — {x.Reason}");
        Section("Pages with legacy code blocks removed", DroppedCodeBlocks.OrderByDescending(x => x.Value), x => $"`{x.Key}` — {x.Value}");
        Section("Pages with sections removed", DroppedSections.OrderByDescending(x => x.Value), x => $"`{x.Key}` — {x.Value}");
        Section("API types with members removed", DroppedMembers.OrderByDescending(x => x.Value), x => $"`{x.Key}` — {x.Value}");
        File.WriteAllText(outDir, sb.ToString());
    }
}

// =====================================================================================
// Guides (DocFX markdown)
// =====================================================================================
class GuideBuilder(GuideRules r, string src, LinkRegistry links, Report report)
{
    class Page
    {
        public required string Rel;       // path relative to guides root
        public required string OutRel;    // path relative to output root
        public string Uid = "", Title = "", Body = "";
        public int LegacyHits, ModernHits;
        public LinkRegistry.Target Target = null!;
        public bool Dropped;
    }

    readonly string _root = Path.Combine(src, r.Root);
    readonly string _tilde = Path.Combine(src, r.TildeRoot);
    readonly Regex[] _exclude = Rx.All(r.ExcludePaths), _preserve = Rx.All(r.PreserveLegacyCodePaths),
        _dropHead = Rx.All(r.DropSectionHeadings), _dropLine = Rx.All(r.DropLines), _dropInc = Rx.All(r.DropIncludeTitles),
        _legacyCode = Rx.All(r.LegacyCodePatterns), _legacyPage = Rx.All(r.LegacyPagePatterns), _modernPage = Rx.All(r.ModernPagePatterns);
    readonly List<Page> _pages = [];
    public static string? DumpRel;   // --dump <path>: print one page before/after cleaning (for tuning rules)

    public void Load()
    {
        foreach (var file in Directory.EnumerateFiles(_root, "*.md", SearchOption.AllDirectories).Order())
        {
            var rel = Paths.Norm(Path.GetRelativePath(_root, file));
            if (Path.GetFileName(rel).StartsWith('_')) continue;                // partials: only used via include
            var raw = File.ReadAllText(file);
            report.TokensIn += Tok.Estimate(raw);
            var body = Md.StripFrontMatter(raw, out var fm);
            var title = Md.Title(body) is { Length: > 0 } t ? t : Path.GetFileNameWithoutExtension(rel);
            var page = new Page { Rel = rel, OutRel = "guides/" + rel, Uid = fm.GetValueOrDefault("uid", ""), Title = StripMdInline(title) };
            var keep = KeepReason(rel) is not { } reason;
            page.Target = new LinkRegistry.Target(page.OutRel, page.Title, keep);
            if (page.Uid != "") links.AddUid(page.Uid, page.Target);
            links.AddPath("src:" + Paths.Norm(Path.GetRelativePath(_tilde, file)), page.Target);
            links.AddPath("site:" + Path.ChangeExtension(rel, ".html"), page.Target);   // docs/<rel>.html
            if (!keep) { report.DroppedPages.Add((rel, KeepReason(rel)!)); continue; }

            var expanded = Expand(file, body, 0, []);
            if (page.Uid != "" && expanded.Trim().Length < 300 &&
                Regex.Match(expanded, @"moved\s+to\b[^\n]*?\(xref:(?<u>[^)#\s]+)", RegexOptions.IgnoreCase) is { Success: true } mv)
                links.AddAlias(page.Uid, mv.Groups["u"].Value);
            page.LegacyHits = _legacyPage.Sum(x => x.Matches(expanded).Count);
            page.ModernHits = _modernPage.Sum(x => x.Matches(expanded).Count);
            page.Body = Clean(rel, expanded);
            if (DumpRel != null && rel.Equals(DumpRel, StringComparison.OrdinalIgnoreCase))
                Console.WriteLine($"===== EXPANDED {rel}\n{expanded}\n===== CLEANED\n{page.Body}\n=====");
            _pages.Add(page);
        }
    }

    string? KeepReason(string rel)
    {
        if (_exclude.First(rel) is { } x) return $"path excluded (`{x}`)";
        foreach (var v in r.VersionedPaths)
        {
            var m = Regex.Match(rel, v.Pattern, RegexOptions.IgnoreCase);
            if (m.Success && int.TryParse(m.Groups["v"].Value, out var ver) && ver < v.MinVersion) return $"version {ver} < {v.MinVersion}";
        }
        return null;
    }

    public void ApplyLegacyPageDrops()
    {
        foreach (var p in _pages)
        {
            string? why = null;
            if (!_preserve.Any(p.Rel) && p.LegacyHits >= r.DropPageLegacyThreshold && p.ModernHits == 0)
                why = $"legacy page ({p.LegacyHits} legacy hits, no modern API)";
            else if (BodyChars(p.Body) < r.MinBodyChars)
                why = "empty after pruning";
            if (why == null) continue;
            p.Dropped = true;
            links.SetKept(p.Target, false);
            report.DroppedPages.Add((p.Rel, why));
        }
    }

    static int BodyChars(string md) => Regex.Replace(md, @"^#.*$", "", RegexOptions.Multiline).Trim().Length;

    // ---- include expansion ----
    static readonly Regex Include = new(@"\[!include\[(?<t>[^\]]*)\]\((?<p>[^)]+)\)\]", RegexOptions.IgnoreCase);
    static readonly Regex CodeInclude = new(@"\[!code-(?<lang>[\w-]+)\[[^\]]*\]\((?<p>[^)]+)\)\]", RegexOptions.IgnoreCase);
    // Not images, and not the inner [..](path) of [!include[..](path)] / [!code-x[..](path)].
    static readonly Regex MdLink = new(@"(?<!\!|(?i:!include)|(?i:!code-)[\w-]+)\[(?<t>(?:[^\[\]]|\[[^\]]*\])*)\]\((?<h>[^)\s]+)(?:\s+""[^""]*"")?\)");

    string ResolveFile(string fromFile, string p)
    {
        p = WebUtility.UrlDecode(p.Trim().Trim('"', '<', '>'));
        return Path.GetFullPath(p.StartsWith("~/") ? Path.Combine(_tilde, p[2..]) : Path.Combine(Path.GetDirectoryName(fromFile)!, p));
    }

    string Expand(string file, string body, int depth, HashSet<string> stack)
    {
        stack = [.. stack, file];
        // Make this file's own relative .md links location-independent before it gets inlined elsewhere.
        body = Md.MapProse(body, s => MdLink.Replace(s, m =>
        {
            var h = m.Groups["h"].Value;
            if (h.Contains(':') || h.StartsWith('#') || h.StartsWith('/')) return m.Value;
            var hashAt = h.IndexOf('#');
            var path = hashAt >= 0 ? h[..hashAt] : h;
            if (!path.EndsWith(".md", StringComparison.OrdinalIgnoreCase)) return m.Value;
            var abs = ResolveFile(file, path);
            return $"[{m.Groups["t"].Value}](src:{Paths.Norm(Path.GetRelativePath(_tilde, abs))}{(hashAt >= 0 ? h[hashAt..] : "")})";
        }));

        body = Md.MapProse(body, s => CodeInclude.Replace(s, m =>
        {
            var p = m.Groups["p"].Value;
            string? region = null;
            var cut = p.IndexOfAny(['#', '?']);
            if (cut >= 0) { if (p[cut] == '#') region = p[(cut + 1)..]; p = p[..cut]; }
            var f = ResolveFile(file, p);
            if (!File.Exists(f)) return "";
            var code = File.ReadAllText(f).Replace("\r\n", "\n");
            if (region != null && Regex.Match(code, $@"#region\s+{Regex.Escape(region)}\s*\n(?<c>[\s\S]*?)\n\s*(//\s*)?#endregion") is { Success: true } rm)
                code = rm.Groups["c"].Value;
            return $"\n```{m.Groups["lang"].Value}\n{code.Trim('\n')}\n```\n";
        }));

        return Md.MapProse(body, s => Include.Replace(s, m =>
        {
            var title = m.Groups["t"].Value.Trim().Trim('"');
            if (_dropInc.Any(title) || depth > 6) return "";
            var f = ResolveFile(file, m.Groups["p"].Value);
            if (!File.Exists(f) || stack.Contains(f)) return "";
            // Path/version rules also apply to included files (e.g. "all changes" pages that include v12's notes).
            var incRel = Paths.Norm(Path.GetRelativePath(_root, f));
            if (!incRel.StartsWith("..") && KeepReason(incRel) != null) return "";
            var inc = Md.StripFrontMatter(File.ReadAllText(f), out _);
            return Expand(f, inc, depth + 1, stack).Trim('\n');
        }));
    }

    // ---- cleaning ----
    static readonly string HtmlTags = "div|span|p|br|hr|section|figure|figcaption|center|small|sup|sub|font|table|thead|tbody|tr|td|th|ul|ol|li|details|summary|nav|header|footer|article|aside|main|label|button|input|video|source|picture|i|b|u|em|strong|kbd|h[1-6]";
    static readonly Regex Alert = new(@"\[!(NOTE|TIP|WARNING|IMPORTANT|CAUTION)\]", RegexOptions.IgnoreCase);

    string Clean(string rel, string md)
    {
        var preserveCode = _preserve.Any(rel);
        // Legacy code blocks
        var parts = Md.Split(md);
        int droppedCode = 0;
        if (!preserveCode)
        {
            var kept = new List<(bool Code, string Text)>();
            foreach (var p in parts)
            {
                if (!(p.Code && _legacyCode.Any(p.Text))) { kept.Add(p); continue; }
                droppedCode++;
                // Also drop a dangling lead-in such as "Here's an example:" right before the removed block.
                if (kept.Count > 0 && !kept[^1].Code)
                    kept[^1] = (false, Regex.Replace(kept[^1].Text, @"\n[^\n]{0,80}:[ \t]*\n\s*$", "\n"));
            }
            parts = kept;
        }
        if (droppedCode > 0) report.DroppedCodeBlocks[rel] = droppedCode;
        md = Md.Join(parts);

        md = Md.MapProse(md, s =>
        {
            s = Regex.Replace(s, @"<!--[\s\S]*?-->", "");
            s = Regex.Replace(s, @"<(style|script|iframe|svg)\b[\s\S]*?</\1>", "", RegexOptions.IgnoreCase);
            s = Regex.Replace(s, @"<img\b[^>]*>", "", RegexOptions.IgnoreCase);
            s = Regex.Replace(s, @"!\[[^\]]*\]\([^)]*\)", "");                                   // markdown images
            s = Regex.Replace(s, @"<a\b[^>]*href=""(?<h>[^""]+)""[^>]*>(?<t>[\s\S]*?)</a>", m =>
                m.Groups["t"].Value.Trim() is { Length: > 0 } t ? $"[{t}]({m.Groups["h"].Value})" : "", RegexOptions.IgnoreCase);
            s = Regex.Replace(s, @"<li\b[^>]*>", "\n- ", RegexOptions.IgnoreCase);
            s = Regex.Replace(s, $@"</?({HtmlTags})\b[^>]*/?>", "", RegexOptions.IgnoreCase);
            s = Regex.Replace(s, @"(?<!\!)\[\s*\]\([^)]*\)", "");                                 // empty links left by images
            s = Alert.Replace(s, m => $"**{char.ToUpper(m.Groups[1].Value[0])}{m.Groups[1].Value[1..].ToLower()}:**");
            s = string.Join('\n', s.Split('\n').Where(l => !_dropLine.Any(l)));
            s = s.Replace("&nbsp;", " ");
            return s;
        });

        md = VersionNotes.Strip(md);
        md = DropSections(rel, md);
        md = DropEmptyHeadings(md);
        // Remove leftover empty blockquote lines and collapse
        md = Md.MapProse(md, s => Regex.Replace(s, @"^\s*>\s*$\n(?=\s*(>\s*)?$)", "", RegexOptions.Multiline));
        return Md.Tidy(md);
    }

    static readonly Regex Heading = new(@"^(?<h>#{1,6})\s+(?<t>.*?)\s*#*\s*$");

    string DropSections(string rel, string md)
    {
        var sb = new StringBuilder();
        int dropLevel = 0, count = 0;
        foreach (var (code, text) in Md.Split(md))
        {
            if (code) { if (dropLevel == 0) sb.Append(text); continue; }
            foreach (var line in text.TrimEnd('\n').Split('\n'))
            {
                var h = Heading.Match(line);
                if (h.Success)
                {
                    var lvl = h.Groups["h"].Length;
                    if (dropLevel > 0 && lvl <= dropLevel) dropLevel = 0;
                    if (dropLevel == 0 && lvl > 1 && _dropHead.Any(StripMdInline(h.Groups["t"].Value))) { dropLevel = lvl; count++; }
                }
                if (dropLevel == 0) sb.Append(line).Append('\n');
            }
        }
        if (count > 0) report.DroppedSections[rel] = count;
        return sb.ToString();
    }

    /// <summary>Removes headings with no content before the next heading of the same or higher level.</summary>
    static string DropEmptyHeadings(string md)
    {
        var parts = Md.Split(md);
        var lines = new List<(bool Code, string Line)>();
        foreach (var (code, text) in parts)
            if (code) lines.Add((true, text.TrimEnd('\n')));
            else lines.AddRange(text.TrimEnd('\n').Split('\n').Select(l => (false, l)));
        bool changed = true;
        while (changed)
        {
            changed = false;
            for (int i = 0; i < lines.Count; i++)
            {
                if (lines[i].Code) continue;
                var h = Heading.Match(lines[i].Line);
                if (!h.Success || h.Groups["h"].Length == 1) continue;
                var lvl = h.Groups["h"].Length;
                int j = i + 1;
                while (j < lines.Count && !lines[j].Code && lines[j].Line.Trim() is "" or "---" or "***" or "___") j++;
                var nextIsHeading = j >= lines.Count || (!lines[j].Code && Heading.Match(lines[j].Line) is { Success: true } n && n.Groups["h"].Length <= lvl);
                if (nextIsHeading) { lines.RemoveRange(i, j - i); changed = true; i--; }
            }
        }
        return string.Join('\n', lines.Select(l => l.Line)) + "\n";
    }

    static string StripMdInline(string s) => Regex.Replace(s, @"\[([^\]]*)\]\([^)]*\)", "$1").Replace("**", "").Replace("`", "").Trim();

    // ---- link resolution + write ----
    static readonly Regex XrefAngle = new(@"<xref:(?<u>[^>\s]+)>");
    static readonly Regex AtUid = new(@"(?<![\w@`/\\.])@(?<u>[A-Za-z][\w$\-]*(?:\.[\w$\-]+)+)");

    public List<(string OutRel, string Title, string Summary)> Write(string outDir)
    {
        var res = new List<(string, string, string)>();
        foreach (var p in _pages.Where(p => !p.Dropped))
        {
            var me = p.OutRel;
            string Link(LinkRegistry.Target? t, string text, string hash = "") =>
                t is { Kept: true } ? $"[{text}]({Paths.Rel(me, t.OutPath)}{hash})" : text;

            var body = Md.MapProse(p.Body, s =>
            {
                s = MdLink.Replace(s, m =>
                {
                    var text = m.Groups["t"].Value; var h = m.Groups["h"].Value;
                    if (h.StartsWith("xref:", StringComparison.OrdinalIgnoreCase))
                    {
                        var uid = h[5..]; var hash = uid.Contains('#') ? uid[uid.IndexOf('#')..] : "";
                        var t = links.Uid(uid);
                        return Link(t, text.Length > 0 ? text : t?.Title ?? uid, hash);
                    }
                    if (h.StartsWith("src:"))
                    {
                        var hashAt = h.IndexOf('#');
                        var t = links.Path_(hashAt >= 0 ? h[..hashAt] : h);
                        return Link(t, text, hashAt >= 0 ? h[hashAt..] : "");
                    }
                    if (h.StartsWith('@')) return Link(links.Uid(h[1..]), text);
                    return m.Value;
                });
                s = XrefAngle.Replace(s, m => links.Uid(m.Groups["u"].Value) is { } t ? Link(t, t.Title) : m.Groups["u"].Value);
                s = AtUid.Replace(s, m => links.Uid(m.Groups["u"].Value) is { } t ? Link(t, t.Title) : m.Value);
                return s;
            });

            // Safety net for malformed source markdown: no unresolved DocFX link may survive.
            body = Regex.Replace(body, @"\[(?<t>[^\]\n]*)\]\((?:xref|src):[^)\n]*\)", m => m.Groups["t"].Value);
            body = Regex.Replace(body, @"\[!include\[[^\]]*\]\([^)]*\)\]", "", RegexOptions.IgnoreCase);
            var header = p.Uid != "" ? $"<!-- uid: {p.Uid} -->\n" : "";
            var path = Path.Combine(outDir, p.OutRel);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, header + Md.Tidy(body));
            res.Add((p.OutRel, p.Title, Md.Summary(body)));
        }
        return res;
    }
}

// =====================================================================================
// API reference (DocFX-generated HTML -> compact markdown)
// =====================================================================================
class ApiBuilder(ApiRules r, ApiSet set, string src, LinkRegistry links, Report report)
{
    public class TypeDoc
    {
        public required string Uid, File, OutRel, Kind, Name, Ns;
        public string Summary = "";
        public bool Wip, Dropped;
        public IElement Article = null!;
        public LinkRegistry.Target Target = null!;
    }

    public ApiSet Set => set;
    public readonly List<TypeDoc> Types = [];
    public readonly Dictionary<string, (string OutRel, string Conceptual)> Namespaces = [];
    readonly Regex[] _exclude = Rx.All(r.ExcludeTypes);
    readonly string _dir = Path.Combine(src, set.HtmlDir);

    internal static bool HasAttr(string decl, IEnumerable<string> attrs) =>
        attrs.Any(a => Regex.IsMatch(decl, $@"\[\s*(\w+\.)*{Regex.Escape(a)}"));   // prefix match: InternalApi_DoNotUse_May...

    public void Load()
    {
        if (!Directory.Exists(_dir)) { Console.WriteLine($"  (skipping API set {set.Name}: {_dir} missing)"); return; }
        var parser = new HtmlParser();
        foreach (var file in Directory.EnumerateFiles(_dir, "*.html").Order())
        {
            var doc = parser.ParseDocument(File.ReadAllText(file));
            var art = doc.QuerySelector("article[data-uid]");
            if (art == null) continue;
            var uid = art.GetAttribute("data-uid")!;
            var h1 = art.QuerySelector("h1");
            var heading = OwnText(h1);
            var sp = heading.IndexOf(' ');
            var kind = sp > 0 ? heading[..sp] : "Type";
            var name = sp > 0 ? heading[(sp + 1)..].Trim() : heading;
            var baseName = Path.GetFileNameWithoutExtension(file);
            var outRel = $"{set.OutDir}/{baseName}.md";
            report.TokensIn += Tok.Estimate(Squash(art.TextContent));

            if (kind == "Namespace")
            {
                var conceptual = art.QuerySelector(":scope > div.markdown.conceptual, :scope > div.markdown.summary");
                var t = new LinkRegistry.Target(outRel, uid, false);
                links.AddUid(uid, t); links.AddPath($"api:{set.Name}:{baseName}.html", t);
                Namespaces[uid] = (outRel, conceptual == null ? "" : conceptual.InnerHtml);
                continue;
            }

            var ns = art.QuerySelectorAll(".facts dl").FirstOrDefault(d => d.QuerySelector("dt")?.TextContent.Trim() == "Namespace")
                ?.QuerySelector("dd")?.TextContent.Trim() ?? "";
            if (ns == "") ns = uid.Contains('.') ? uid[..uid.LastIndexOf('.')] : "(global)";
            var decl = art.QuerySelector(":scope > div.codewrapper code")?.TextContent ?? "";
            var td = new TypeDoc
            {
                Uid = uid, File = baseName, OutRel = outRel, Kind = kind.ToLowerInvariant(), Name = name, Ns = ns, Article = art,
                Summary = Squash(art.QuerySelector(":scope > div.markdown.summary")?.TextContent ?? ""),
                Wip = HasAttr(decl, r.WipAttributes),
            };
            string? why = HasAttr(decl, r.DropTypeAttributes) ? "attribute: " + r.DropTypeAttributes.First(a => HasAttr(decl, [a]))
                : _exclude.First(uid) is { } x ? $"excluded (`{x}`)" : null;
            td.Dropped = why != null;
            td.Target = new LinkRegistry.Target(outRel, name, !td.Dropped);
            links.AddUid(uid, td.Target);
            links.AddPath($"api:{set.Name}:{baseName}.html", td.Target);
            if (td.Dropped) report.DroppedTypes.Add((uid, why!));
            Types.Add(td);
        }
        // Namespaces are only linkable if they have kept types and own text.
        foreach (var (ns, info) in Namespaces)
            if (Types.Any(t => t.Ns == ns && !t.Dropped) && Squash(StripTags(info.Conceptual)).Length > 0)
            {
                var t = new LinkRegistry.Target(info.OutRel, ns, true);
                links.AddUid(ns, t);
                links.AddPath($"api:{set.Name}:{Path.GetFileNameWithoutExtension(info.OutRel)}.html", t);
            }
    }

    public List<string> Write(string outDir)
    {
        var written = new List<string>();
        foreach (var t in Types.Where(t => !t.Dropped))
        {
            var md = new HtmlToMd(this, t.OutRel, links, src).Type(t, r, report);
            var path = Path.Combine(outDir, t.OutRel);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, Md.Tidy(md));
            written.Add(t.OutRel);
        }
        foreach (var (ns, info) in Namespaces)
        {
            var kept = Types.Where(t => t.Ns == ns && !t.Dropped).OrderBy(t => t.Name).ToList();
            if (kept.Count == 0 || links.Uid(ns) is not { Kept: true }) continue;
            var conv = new HtmlToMd(this, info.OutRel, links, src);
            var sb = new StringBuilder($"# Namespace {ns}\n\n");
            sb.Append(conv.Convert(new HtmlParser().ParseDocument("<body>" + info.Conceptual + "</body>").Body!).Trim()).Append("\n\n");
            foreach (var t in kept) sb.Append($"- [{t.Name}]({Paths.Rel(info.OutRel, t.OutRel)}) {t.Kind}{(t.Wip ? " (WIP)" : "")} — {t.Summary}\n");
            var path = Path.Combine(outDir, info.OutRel);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, Md.Tidy(sb.ToString()));
        }
        return written;
    }

    internal static string OwnText(IElement? e)
    {
        if (e == null) return "";
        var clone = (IElement)e.Clone();
        foreach (var a in clone.QuerySelectorAll("a.header-action, .header-action")) a.Remove();
        return Squash(clone.TextContent);
    }
    internal static string Squash(string s) => Regex.Replace(s, @"\s+", " ").Trim();
    static string StripTags(string html) => Regex.Replace(html, "<[^>]+>", " ");
}

/// <summary>Converts DocFX API article HTML into compact markdown.</summary>
class HtmlToMd(ApiBuilder owner, string me, LinkRegistry links, string src)
{
    // Resolve a DocFX href (relative to the API html dir) to a link in our output.
    string? Href(string href)
    {
        if (href.StartsWith("http", StringComparison.OrdinalIgnoreCase) || href.StartsWith("mailto:")) return href;
        var hashAt = href.IndexOf('#');
        var file = hashAt >= 0 ? href[..hashAt] : href;
        if (file == "") return null;
        var t = links.Path_($"api:{owner.Set.Name}:{file}");
        if (t == null)
        {
            // Link from the API out to a guide page: docs/<set>/../../basics/x.html -> pages/basics/x.md
            var site = Path.GetFullPath(Path.Combine(src, owner.Set.HtmlDir, file));
            var docsRoot = Path.GetFullPath(Path.Combine(src, "docs"));
            if (site.StartsWith(docsRoot, StringComparison.OrdinalIgnoreCase))
                t = links.Path_("site:" + Paths.Norm(Path.GetRelativePath(docsRoot, site)));
        }
        return t is { Kept: true } ? Paths.Rel(me, t.OutPath) : null;
    }

    public string Convert(INode node)
    {
        var sb = new StringBuilder();
        Walk(node, sb);
        return Regex.Replace(sb.ToString(), @"\n{3,}", "\n\n");
    }

    void Children(INode n, StringBuilder sb) { foreach (var c in n.ChildNodes) Walk(c, sb); }

    string ConvertChildren(INode n)
    {
        var sb = new StringBuilder();
        Children(n, sb);
        return Regex.Replace(sb.ToString(), @"\n{3,}", "\n\n");
    }

    void Walk(INode n, StringBuilder sb)
    {
        if (n is IText t) { sb.Append(Regex.Replace(t.Data, @"\s+", " ")); return; }
        if (n is not IElement e) { Children(n, sb); return; }
        switch (e.LocalName)
        {
            case "p": sb.Append("\n\n"); Children(e, sb); sb.Append("\n\n"); break;
            case "br": sb.Append('\n'); break;
            case "img": case "script": case "style": break;
            case "strong": case "b": Wrap(e, sb, "**"); break;
            case "em": case "i": Wrap(e, sb, "*"); break;
            case "code":
                if (e.ParentElement?.LocalName == "pre") { sb.Append(e.TextContent); break; }
                var code = e.TextContent.Trim();
                if (code.Length > 0) sb.Append('`').Append(code).Append('`');
                else Children(e, sb);   // DocFX wraps xref links in empty <code>
                break;
            case "pre":
                var lang = Regex.Match(e.QuerySelector("code")?.ClassName ?? "", @"lang-([\w#+-]+)").Groups[1].Value;
                sb.Append($"\n\n```{(lang == "" ? "" : lang)}\n").Append(e.TextContent.Trim('\n')).Append("\n```\n\n");
                break;
            case "a":
                var text = Regex.Replace(e.TextContent, @"\s+", " ").Trim();
                var href = e.GetAttribute("href");
                var target = href == null ? null : Href(href);
                if (target == null || text == "" || target.Contains("learn.microsoft.com")) sb.Append(text);
                else if (target == text) sb.Append('<').Append(target).Append('>');
                else sb.Append($"[{text}]({target})");
                break;
            case "ul": case "ol":
                sb.Append('\n');
                int i = 0;
                foreach (var li in e.Children.Where(c => c.LocalName == "li"))
                {
                    var inner = Convert(li).Trim().Replace("\n", "\n  ");
                    sb.Append(e.LocalName == "ol" ? $"{++i}. " : "- ").Append(inner).Append('\n');
                }
                sb.Append('\n');
                break;
            case "h1": case "h2": case "h3": case "h4": case "h5": case "h6":
                sb.Append("\n\n**").Append(Regex.Replace(e.TextContent, @"\s+", " ").Trim()).Append("**\n\n");
                break;
            case "table":
                sb.Append("\n\n");
                foreach (var row in e.QuerySelectorAll("tr"))
                {
                    var cells = row.Children.Where(c => c.LocalName is "td" or "th").Select(c => Convert(c).Trim().Replace("\n", " ")).ToList();
                    sb.Append("| ").Append(string.Join(" | ", cells)).Append(" |\n");
                    if (row.Children.Any(c => c.LocalName == "th")) sb.Append('|').Append(string.Concat(cells.Select(_ => " --- |"))).Append('\n');
                }
                sb.Append('\n');
                break;
            case "div" when e.ClassList.Any(c => c is "NOTE" or "TIP" or "WARNING" or "IMPORTANT" or "CAUTION"):
                var label = e.ClassList.First(c => c is "NOTE" or "TIP" or "WARNING" or "IMPORTANT" or "CAUTION");
                var clone = (IElement)e.Clone();
                clone.QuerySelector("h5")?.Remove();
                var body = ConvertChildren(clone).Trim();
                sb.Append($"\n\n> **{label[0]}{label[1..].ToLower()}:** ").Append(body.Replace("\n", "\n> ")).Append("\n\n");
                break;
            default: Children(e, sb); break;
        }
    }

    void Wrap(IElement e, StringBuilder sb, string w)
    {
        var inner = ConvertChildren(e).Trim();
        if (inner.Length > 0) sb.Append(w).Append(inner).Append(w);
    }

    string Block(IElement? e) => e == null ? "" : Convert(e).Trim();

    static readonly Regex AttrLine = new(@"^\s*\[[\w.]+(\(.*\))?\]\s*$", RegexOptions.Multiline);
    static string CleanSig(string sig) => Regex.Replace(AttrLine.Replace(sig, ""), @"\s+", " ").Trim();

    public string Type(ApiBuilder.TypeDoc t, ApiRules r, Report report)
    {
        var art = t.Article;
        var sb = new StringBuilder();
        sb.Append($"# {t.Name} ({t.Kind}){(t.Wip ? " (WIP)" : "")}\n\n");
        sb.Append($"ns `{t.Ns}`");
        var decl = art.QuerySelector(":scope > div.codewrapper code")?.TextContent ?? "";
        if (decl != "") sb.Append($" · `{CleanSig(decl)}`");
        sb.Append("\n\n");

        var kids = art.Children.ToList();
        int start = kids.FindIndex(k => k.LocalName == "div" && k.ClassList.Contains("codewrapper")) + 1;
        if (start <= 0) start = kids.FindIndex(k => k.LocalName == "h1") + 1;
        sb.Append(Block(art.QuerySelector(":scope > div.markdown.summary"))).Append("\n\n");
        sb.Append(Block(art.QuerySelector(":scope > div.markdown.conceptual"))).Append("\n\n");

        string? lastMember = null;
        int dropped = 0;
        for (int i = start; i < kids.Count; i++)
        {
            var k = kids[i];
            switch (k.LocalName)
            {
                case "h2":
                    sb.Append($"\n## {ApiBuilder.OwnText(k)}\n\n");
                    lastMember = null;
                    break;
                case "h3":
                    // Member: gather everything until next h2/h3
                    var block = new List<IElement>();
                    while (i + 1 < kids.Count && kids[i + 1].LocalName is not ("h2" or "h3")) block.Add(kids[++i]);
                    var m = Member(k, block, r, ref lastMember);
                    if (m == null) dropped++; else sb.Append(m);
                    break;
                case "dl" when k.ClassList.Contains("typelist"):
                    sb.Append(TypeList(k, r));
                    break;
                case "dl" when k.ClassList.Contains("parameters"):
                    sb.Append(Params(k)).Append('\n');
                    break;
                case "h4": case "h5":
                    sb.Append($"\n**{ApiBuilder.OwnText(k)}**\n\n");
                    break;
                case "div" when k.ClassList.Contains("markdown") || k.ClassList.Contains("codewrapper"):
                    sb.Append(Block(k)).Append("\n\n");
                    break;
                case "table":
                    sb.Append(Convert(k)).Append('\n');
                    break;
            }
        }
        if (dropped > 0) report.DroppedMembers[t.Uid] = dropped;
        return VersionNotes.Strip(HoistCommonParams(sb.ToString()));
    }

    static readonly Regex ParamLine = new(@"^- `[^`]+`: .+$", RegexOptions.Multiline);

    /// <summary>Parameter docs repeated verbatim on several members are listed once at the top of the type.</summary>
    static string HoistCommonParams(string md)
    {
        // Only names whose every occurrence has the identical description (otherwise "same meaning" would be a lie).
        var common = ParamLine.Matches(md).Select(m => m.Value)
            .GroupBy(l => l[..(l.IndexOf("`:", 3, StringComparison.Ordinal) + 1)])
            .Where(g => g.Count() >= 2 && g.Distinct().Count() == 1)
            .Select(g => g.First()).ToHashSet();
        if (common.Count == 0) return md;
        var body = string.Join('\n', md.Split('\n').Where(l => !common.Contains(l)));
        var firstSection = body.IndexOf("\n## ", StringComparison.Ordinal);
        var block = "\n## Common parameters\n\nSame meaning wherever these parameter names appear below:\n\n" + string.Join('\n', common.Order()) + "\n";
        return firstSection < 0 ? body + block : body.Insert(firstSection, "\n" + block);
    }

    string? Member(IElement h3, List<IElement> block, ApiRules r, ref string? lastMember)
    {
        var sigEl = block.FirstOrDefault(b => b.ClassList.Contains("codewrapper"));
        var rawSig = sigEl?.TextContent ?? "";
        if (ApiBuilder.HasAttr(rawSig, r.DropMemberAttributes)) return null;
        var wip = r.WipAttributes.Any(a => rawSig.Contains(a));

        var title = ApiBuilder.OwnText(h3);
        var name = title.Contains('(') ? title[..title.IndexOf('(')] : title;
        var sb = new StringBuilder();
        if (name != lastMember) sb.Append($"### {name}\n\n");
        lastMember = name;
        if (rawSig != "") sb.Append('`').Append(CleanSig(rawSig)).Append('`').Append(wip ? " (WIP)" : "").Append("\n\n");

        string? section = null;
        foreach (var b in block)
        {
            if (b.LocalName is "h4" or "h5") { section = ApiBuilder.OwnText(b); continue; }
            if (b == sigEl) continue;
            if (b.LocalName == "div" && b.ClassList.Contains("markdown"))
            {
                var txt = Block(b);
                if (txt == "") continue;
                if (b.ClassList.Contains("remarks") || b.ClassList.Contains("example") || section is "Remarks" or "Examples")
                    // A block (fence, list, quote) must start on its own line or the markdown breaks.
                    sb.Append($"{section ?? "Remarks"}:").Append(Regex.IsMatch(txt, @"^(```|[-*>]\s|\d+\.\s|\|)") ? "\n\n" : " ");
                sb.Append(txt).Append("\n\n");
            }
            else if (b.LocalName == "dl" && b.ClassList.Contains("parameters"))
            {
                var p = Params(b, section);
                if (p != "") sb.Append(p).Append('\n');
            }
            else if (b.LocalName == "div" && b.ClassList.Contains("codewrapper"))
                sb.Append(Block(b)).Append("\n\n");
            else if (b.LocalName == "table")
                sb.Append(Convert(b)).Append('\n');
        }
        return sb.ToString();
    }

    /// <summary>Parameters / Returns / Property Value / Exceptions / Fields: only entries that carry a description.</summary>
    string Params(IElement dl, string? section = null)
    {
        var sb = new StringBuilder();
        var items = dl.Children.ToList();
        for (int i = 0; i < items.Count; i++)
        {
            if (items[i].LocalName != "dt") continue;
            var dt = items[i];
            var dd = i + 1 < items.Count && items[i + 1].LocalName == "dd" ? items[i + 1] : null;
            var desc = dd == null ? "" : Convert(dd).Trim().Replace("\n\n", "\n").Replace("\n", " ");
            var dtCode = dt.QuerySelectorAll("code").Select(c => c.TextContent.Trim()).FirstOrDefault(c => c != "");
            var dtText = ApiBuilder.Squash(dt.TextContent);
            if (desc == "") continue;
            switch (section)
            {
                case "Returns": case "Property Value": case "Field Value":
                    sb.Append($"{section}: {desc}\n"); break;
                case "Exceptions":
                    sb.Append($"Throws `{dtText}`: {desc}\n"); break;
                default:
                    // Parameter: "<type> <code>name</code>" -> use name; enum field: id-only dt -> use id
                    var nm = dtCode ?? (dtText != "" ? dtText : dt.Id?.Split('_').Last() ?? "");
                    sb.Append($"- `{nm}`: {desc}\n"); break;
            }
        }
        return sb.ToString();
    }

    string TypeList(IElement dl, ApiRules r)
    {
        var label = dl.QuerySelector("dt")?.TextContent.Trim() ?? "";
        var anchors = dl.QuerySelectorAll("dd a").ToList();
        var plain = dl.QuerySelectorAll("dd > div, dd > span").Select(x => ApiBuilder.Squash(x.TextContent)).Where(x => x != "").ToList();
        string LinkFor(IElement a, string text) => a.GetAttribute("href") is { } h && Href(h) is { } t && !t.StartsWith("http") ? $"[{text}]({t})" : text;

        if (label == "Inherited Members")
        {
            // Collapse "ITyped.Bool(...)" etc. into the distinct declaring types.
            var types = anchors.Select(a =>
            {
                var tx = ApiBuilder.Squash(a.TextContent);
                var head = Regex.Replace(tx, @"\(.*$", "");
                var cut = head.LastIndexOf('.');
                var tn = cut > 0 ? head[..cut] : head;
                var href = a.GetAttribute("href") ?? "";
                var file = href.Contains('#') ? href[..href.IndexOf('#')] : href;
                return (Name: tn, Link: LinkFor(a, tn), File: file);
            }).Where(x => !x.Name.StartsWith("object") && x.Name != "")
              .GroupBy(x => x.Name).Select(g => g.First().Link).ToList();
            return types.Count == 0 ? "" : $"Inherited members from: {string.Join(", ", types)}\n\n";
        }
        if (label == "Extension Methods")
        {
            if (!r.IncludeExtensionMethods || anchors.Count == 0) return "";
            var names = anchors.Select(a => LinkFor(a, Regex.Replace(ApiBuilder.Squash(a.TextContent), @"\(.*$", "") + "()")).Distinct();
            return $"Extension methods: {string.Join(", ", names)}\n\n";
        }
        // Inheritance / Implements / Derived
        var list = anchors.Count > 0 ? anchors.Select(a => LinkFor(a, ApiBuilder.Squash(a.TextContent))).Distinct().ToList() : plain;
        list = list.Where(x => x != "object").ToList();
        return list.Count == 0 ? "" : $"{label}: {string.Join(", ", list)}\n\n";
    }
}

// =====================================================================================
// Core cheat sheet: member signatures of the most-used types, generated from the API files
// =====================================================================================
static class Core
{
    public static int Write(string outDir, CoreRules r, List<ApiBuilder> apis, string commit)
    {
        if (r.Types.Length == 0) return 0;
        var file = r.File;
        var sb = new StringBuilder();
        sb.Append("# 2sxc v20+ core API cheat sheet\n\n");
        sb.Append($"Generated from 2sic/2sxc-docs @ {commit[..10]}. Signatures only; follow a type's link for parameters, remarks and examples.\n\n");
        sb.Append("Conventions:\n\n");
        sb.Append("- `…npo…` in a signature stands for `NoParamOrder npo = default`. Every parameter after it **must be named**, e.g. `item.String(\"Title\", fallback: \"\")`.\n");
        sb.Append("- Use the typed APIs below (RazorTyped, `MyItem`, `MyModel`, `Kit.*`). Never `dynamic`, `AsDynamic`, `Razor12/14` or `Dnn.*` base classes.\n");
        sb.Append("- Full docs: `INDEX.md` → area indexes. API catalog: `api/dotnet/_index.md`.\n");

        var all = apis.SelectMany(a => a.Types).Where(t => !t.Dropped).ToDictionary(t => t.Uid, StringComparer.OrdinalIgnoreCase);
        foreach (var uid in r.Types)
        {
            if (!all.TryGetValue(uid, out var t)) { Console.WriteLine($"  (core: type {uid} not found or dropped)"); continue; }
            var lines = File.ReadAllLines(Path.Combine(outDir, t.OutRel));
            sb.Append($"\n## [{t.Name}]({t.OutRel}) {t.Kind}\n\n");
            if (t.Summary != "") sb.Append(Short(t.Summary, r.MaxSummaryChars * 2)).Append("\n\n");
            bool inMembers = false, inFence = false;
            for (int i = 0; i < lines.Length; i++)
            {
                if (lines[i].StartsWith("```")) { inFence = !inFence; continue; }
                if (inFence) continue;
                if (lines[i].StartsWith("## ")) { inMembers = MemberSection.IsMatch(lines[i]); continue; }
                if (!inMembers || !SigLine.IsMatch(lines[i])) continue;
                var wip = lines[i].EndsWith("(WIP)");
                var sig = Compact(Regex.Replace(lines[i], @"( \(WIP\))?$", "").Trim('`'));
                // first prose line after the signature = summary
                var summary = "";
                for (int j = i + 1; j < lines.Length && j < i + 6; j++)
                {
                    var l = lines[j].Trim();
                    if (l == "") continue;
                    if (l.StartsWith('#') || l.StartsWith('`') || l.StartsWith("- ") || l.StartsWith('|') || Regex.IsMatch(l, @"^(Remarks|Returns|Property Value|Throws|Examples)\b")) break;
                    summary = Short(Regex.Replace(l, @"\[([^\]]*)\]\([^)]*\)", "$1").Replace("**", ""), r.MaxSummaryChars);
                    break;
                }
                sb.Append($"- `{sig}`{(wip ? " (WIP)" : "")}{(summary != "" ? " — " + summary : "")}\n");
            }
        }
        var md = Md.Tidy(sb.ToString());
        File.WriteAllText(Path.Combine(outDir, file), md);
        return Tok.Estimate(md);
    }

    static readonly Regex MemberSection = new(@"^## (Properties|Methods|Fields|Constructors|Events|Operators)\b");
    static readonly Regex SigLine = new(@"^`[^`]+`( \(WIP\))?$");   // a whole line that is one code span = a member signature

    static string Compact(string sig)
    {
        sig = sig.Replace("NoParamOrder npo = default", "…npo…");
        sig = Regex.Replace(sig, @"^(public|protected|override|virtual|abstract|static|\s)+", "");
        sig = Regex.Replace(sig, @"\s*\{\s*get;\s*\}", "");          // property: "Type Name"
        sig = Regex.Replace(sig, @"\s*\{\s*get;\s*set;\s*\}", " {set}");
        return sig.Trim();
    }

    static string Short(string s, int max) => s.Length > max ? s[..(max - 1)].TrimEnd() + "…" : s;
}

// =====================================================================================
// Indexes
// =====================================================================================
static class Indexes
{
    public static void Write(string outDir, List<(string OutRel, string Title, string Summary)> guides, List<ApiBuilder> apis, string commit, string date)
    {
        // Per-area guide indexes (guides/<area>/_index.md), so agents only load the area they need.
        var areas = guides.GroupBy(g => g.OutRel.Split('/') is { Length: > 2 } s ? s[1] : "_root").OrderBy(g => g.Key).ToList();
        var top = new StringBuilder();
        top.Append($"# 2sxc docs (AI edition)\n\nPruned for 2sxc v20+ (modern Typed/Strong-Typed APIs). Source 2sic/2sxc-docs @ {commit[..10]} ({date[..10]}), built by 2sxc-docs-4ai {Tool.Version}.\n");
        top.Append("Start here, then open one area index. Prefer `grep -r` over reading whole areas.\n\n## Guides\n\n");
        foreach (var area in areas)
        {
            var file = area.Key == "_root" ? "guides/_index.md" : $"guides/{area.Key}/_index.md";
            Directory.CreateDirectory(Path.GetDirectoryName(Path.Combine(outDir, file))!);
            var sb = new StringBuilder($"# Guides: {area.Key}\n\n");
            foreach (var sub in area.GroupBy(g => g.OutRel.Split('/').Length > 3 ? g.OutRel.Split('/')[2] : "").OrderBy(g => g.Key))
            {
                if (sub.Key != "") sb.Append($"\n## {sub.Key}\n\n");
                foreach (var g in sub.OrderBy(g => g.OutRel))
                    sb.Append($"- [{g.Title}]({Paths.Rel(file, g.OutRel)}){(g.Summary != "" ? " — " + g.Summary : "")}\n");
            }
            File.WriteAllText(Path.Combine(outDir, file), Md.Tidy(sb.ToString()));
            top.Append($"- [{area.Key}]({file}) — {area.Count()} pages\n");
        }

        top.Append("\n## API reference\n\n");
        foreach (var api in apis.Where(a => a.Types.Any(t => !t.Dropped)))
        {
            var file = $"{api.Set.OutDir}/_index.md";
            var sb = new StringBuilder($"# API: {api.Set.Name}\n\nOne line per public type. Open a type file for members.\n");
            foreach (var ns in api.Types.Where(t => !t.Dropped).GroupBy(t => t.Ns).OrderBy(g => g.Key))
            {
                var nsLink = api.Namespaces.TryGetValue(ns.Key, out var info) && File.Exists(Path.Combine(outDir, info.OutRel))
                    ? $"[{ns.Key}]({Paths.Rel(file, info.OutRel)})" : ns.Key;
                sb.Append($"\n## {nsLink}\n\n");
                foreach (var t in ns.OrderBy(t => t.Name))
                    sb.Append($"- [{t.Name}]({Paths.Rel(file, t.OutRel)}) {t.Kind}{(t.Wip ? " WIP" : "")}{(t.Summary != "" ? " — " + Trim(Md.Summary(t.Summary, 100)) : "")}\n");
            }
            File.WriteAllText(Path.Combine(outDir, file), Md.Tidy(sb.ToString()));
            top.Append($"- [{api.Set.Name}]({file}) — {api.Types.Count(t => !t.Dropped)} types\n");
        }
        File.WriteAllText(Path.Combine(outDir, "INDEX.md"), Md.Tidy(top.ToString()));

        // llms.txt (https://llmstxt.org): the conventional entry point for agents that fetch over HTTP.
        var llms = new StringBuilder("# 2sxc docs (AI edition)\n\n");
        llms.Append($"> Unofficial, pruned Markdown docs for 2sxc v20+ (DNN & Oqtane CMS): guides plus C#/JS API reference. Legacy APIs removed. Source 2sic/2sxc-docs @ {commit[..10]} ({date[..10]}).\n\n");
        llms.Append("Every page is Markdown. Over HTTP, send `Accept: text/markdown` or add `?raw` to get Markdown instead of HTML.\n\n");
        llms.Append("## Indexes\n\n- [Start index](INDEX.md): areas and API sets\n");
        foreach (var area in areas)
            llms.Append($"- [Guides: {area.Key}]({(area.Key == "_root" ? "guides/_index.md" : $"guides/{area.Key}/_index.md")}): {area.Count()} pages\n");
        foreach (var api in apis.Where(a => a.Types.Any(t => !t.Dropped)))
            llms.Append($"- [API: {api.Set.Name}]({api.Set.OutDir}/_index.md): {api.Types.Count(t => !t.Dropped)} types, one file per type\n");
        File.WriteAllText(Path.Combine(outDir, "llms.txt"), llms.ToString());
    }

    static string Trim(string s, int max = 120) => s.Length > max ? s[..(max - 1)].TrimEnd() + "…" : s;
}
