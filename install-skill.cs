#!/usr/bin/env dotnet
// 2sxc-docs-4ai - https://github.com/Accuraty/2sxc-docs-4ai - MIT License
// Installs the 2sxc-docs skill (skill/2sxc-docs) for Claude Code and Codex, filling in your paths.
// Re-run any time; it only rewrites what changed.
//
//   dotnet run install-skill.cs [-- --agents] [--check] [--uninstall] [--target <skillsDir>]...
//
//   (default)   install into ~/.claude/skills and ~/.codex/skills (honors CLAUDE_CONFIG_DIR, CODEX_HOME)
//   --agents    also install into ~/.agents/skills (shared folder some agents read)
//   --target    install into this skills folder instead of the defaults (repeatable)
//   --check     change nothing; exit 1 if any copy is missing or out of date
//   --uninstall remove the installed copies
#:property PublishAot=false
#:property Nullable=enable

using System.Text;
using System.Text.Json;

const string SkillName = "2sxc-docs";
var scriptDir = AppContext.GetData("EntryPointFileDirectoryPath") as string ?? Environment.CurrentDirectory;
var check = args.Contains("--check");
var uninstall = args.Contains("--uninstall");
if (check && uninstall) { Console.Error.WriteLine("Use --check or --uninstall, not both."); return 2; }
if (args.Length > 0 && args[^1] == "--target") { Console.Error.WriteLine("--target needs a folder."); return 2; }

var source = Path.Combine(scriptDir, "skill", SkillName);
if (!File.Exists(Path.Combine(source, "SKILL.md"))) { Console.Error.WriteLine($"Skill template not found: {source}"); return 2; }

// Paths written into the skill: forward slashes work for every agent and shell on every OS.
var cfgText = File.ReadAllText(Path.Combine(scriptDir, "prune-rules.json"));
using var cfg = JsonDocument.Parse(cfgText, new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true });
var outputDir = cfg.RootElement.GetProperty("outputDir").GetString() ?? "out/2sxc-docs";
string Fwd(string p) => Path.GetFullPath(Path.IsPathRooted(p) ? p : Path.Combine(scriptDir, p)).Replace('\\', '/').TrimEnd('/');
var docsRoot = Fwd(outputDir);
var toolRoot = Fwd(scriptDir);
if (!uninstall && !File.Exists(Path.Combine(docsRoot, "core.md")))
    Console.Error.WriteLine($"WARNING: {docsRoot}/core.md not found. Build the docs first: dotnet run build-docs.cs");

var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
string Env(string name, string fallback) => Environment.GetEnvironmentVariable(name) is { Length: > 0 } v ? v : fallback;
var targets = new List<string>();
for (var i = 0; i < args.Length - 1; i++) if (args[i] == "--target") targets.Add(Path.GetFullPath(args[i + 1]));
if (targets.Count == 0)
{
    targets.Add(Path.Combine(Env("CLAUDE_CONFIG_DIR", Path.Combine(home, ".claude")), "skills"));
    targets.Add(Path.Combine(Env("CODEX_HOME", Path.Combine(home, ".codex")), "skills"));
    if (args.Contains("--agents")) targets.Add(Path.Combine(home, ".agents", "skills"));
}

// Rendered skill: every text file with DOCS_ROOT / TOOL_ROOT replaced.
var files = Directory.EnumerateFiles(source, "*", SearchOption.AllDirectories)
    .Select(f => Path.GetRelativePath(source, f))
    .Order(StringComparer.Ordinal)
    .ToDictionary(r => r, r => File.ReadAllText(Path.Combine(source, r))
        .Replace("DOCS_ROOT", docsRoot).Replace("TOOL_ROOT", toolRoot));

var problems = 0;
foreach (var skills in targets)
{
    var dest = Path.Combine(skills, SkillName);
    if (uninstall)
    {
        if (!Directory.Exists(dest)) { Report(dest, "not installed"); continue; }
        if (!IsOurs(dest)) { Report(dest, "skipped (not this skill)"); problems++; continue; }
        Directory.Delete(dest, recursive: true);
        Report(dest, "removed");
        continue;
    }

    var existed = Directory.Exists(dest);
    // Never overwrite or clean a folder that holds some other skill.
    if (existed && Directory.EnumerateFileSystemEntries(dest).Any() && !IsOurs(dest))
    { Report(dest, "skipped (not this skill)"); problems++; continue; }
    var changed = new List<string>();
    foreach (var (rel, text) in files)
    {
        var path = Path.Combine(dest, rel);
        if (File.Exists(path) && File.ReadAllText(path) == text) continue;
        changed.Add(rel);
        if (check) continue;
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, text, new UTF8Encoding(false));
    }
    // Files we no longer ship (e.g. a renamed reference) are removed.
    var extra = existed
        ? Directory.EnumerateFiles(dest, "*", SearchOption.AllDirectories).Select(f => Path.GetRelativePath(dest, f))
            .Where(r => !files.ContainsKey(r)).Order(StringComparer.Ordinal).ToList()
        : [];
    if (!check) foreach (var r in extra) File.Delete(Path.Combine(dest, r));

    if (check)
    {
        var state = !existed ? "missing" : changed.Count + extra.Count == 0 ? "current" : $"out of date ({string.Join(", ", changed.Concat(extra).Select(r => r.Replace('\\', '/')))})";
        if (state != "current") problems++;
        Report(dest, state);
    }
    else Report(dest, !existed ? "created" : changed.Count + extra.Count == 0 ? "unchanged" : $"updated ({string.Join(", ", changed.Concat(extra).Select(r => r.Replace('\\', '/')))})");
}

if (!check && !uninstall)
{
    Console.WriteLine($"Docs: {docsRoot}");
    Console.WriteLine("Start a new agent session to pick up changes. Claude Code also needs read permission for the docs folder (README-USAGE.md, step 4).");
}
return problems == 0 ? 0 : 1;

bool IsOurs(string dest)
{
    // Exact `name:` in the YAML front matter, so `2sxc-docs-custom` or a mention in the body doesn't count.
    var md = Path.Combine(dest, "SKILL.md");
    if (!File.Exists(md)) return false;
    var lines = File.ReadAllText(md).ReplaceLineEndings("\n").Split('\n');
    if (lines[0].Trim() != "---") return false;
    var names = new List<string>();
    foreach (var line in lines.Skip(1))
    {
        // Ours only if the front matter is closed and its one `name:` is exactly ours.
        if (line.Trim() == "---") return names.Count == 1 && names[0] == SkillName;
        if (System.Text.RegularExpressions.Regex.Match(line, @"^name:\s*(.*?)\s*$") is { Success: true } n) names.Add(n.Groups[1].Value);
    }
    return false; // never closed
}

static void Report(string dest, string state) => Console.WriteLine($"{state,-10} {dest.Replace('\\', '/')}");
