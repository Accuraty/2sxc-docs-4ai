#!/usr/bin/env dotnet
// 2sxc-docs-4ai - https://github.com/Accuraty/2sxc-docs-4ai - MIT License
// Writes a compact, agent-friendly summary of ONE 2sxc app (content types, generated models,
// base classes, views, queries) from its App_Data and AppCode folders.
//
//   dotnet run app-summary.cs -- <appRoot> [--project <dir>] [--out <file>] [--check]
//
// Exit codes:
//    0  written (or, with --check: summary is current)
//   10  --check: sources present, summary missing or out of date -> run without --check
//   20  App_Data/app.xml or the generated AppCode is missing -> the human must refresh the app
//   21  --check: summary out of date AND the refresh looks incomplete or out of order
//    2  bad arguments
#:property PublishAot=false
#:property Nullable=enable

using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml.Linq;

string? Arg(string name) { var i = Array.IndexOf(args, name); return i >= 0 && i + 1 < args.Length ? args[i + 1] : null; }
var check = args.Contains("--check");
var appArg = args.Where((a, i) => !a.StartsWith("--") && (i == 0 || args[i - 1] is not ("--project" or "--out"))).FirstOrDefault();
if (appArg is null || args.Contains("--help"))
{
    Console.Error.WriteLine("Usage: dotnet run app-summary.cs -- <appRoot> [--project <dir>] [--out <file>] [--check]");
    return 2;
}
var appRoot = Path.GetFullPath(appArg).TrimEnd('\\', '/');
if (!Directory.Exists(appRoot)) { Console.Error.WriteLine($"App folder not found: {appRoot}"); return 2; }

var project = Path.GetFullPath(Arg("--project") ?? Paths.GitRoot(appRoot) ?? appRoot).TrimEnd('\\', '/');
var relApp = Paths.Rel(project, appRoot);
var outFile = Arg("--out") is { } o ? Path.GetFullPath(o) : Paths.SummaryFile(project, relApp, Path.GetFileName(appRoot));
Console.Error.WriteLine($"App:     {appRoot}");
Console.Error.WriteLine($"Summary: {outFile}");

var src = AppSources.Load(appRoot);
if (src.Missing.Count > 0)
{
    Console.Error.WriteLine("STATUS 20: the app's generated files are missing locally: " + string.Join(", ", src.Missing));
    Console.Error.WriteLine("The human must refresh the app in the 2sxc Admin UI and copy App_Data + AppCode down (see the 2sxc-docs skill, first-use.md).");
    if (File.Exists(outFile)) Console.Error.WriteLine("An older summary exists; it may be used only as a hint and may be out of date.");
    return 20;
}

var text = Summary.Render(src, relApp, Path.GetFileName(appRoot));
// Compared as bytes: "current" means a rewrite would produce exactly this file (UTF-8, no BOM, LF).
var bytes = new UTF8Encoding(false).GetBytes(text);
var current = File.Exists(outFile) ? File.ReadAllBytes(outFile) : null;
var isCurrent = current is not null && current.AsSpan().SequenceEqual(bytes);

if (check)
{
    if (isCurrent) { Console.Error.WriteLine("STATUS 0: summary is current. Read it."); return 0; }
    if (src.RefreshIssues.Count > 0)
    {
        Console.Error.WriteLine("STATUS 21: the summary is " + (current is null ? "missing" : "out of date") + " and the app refresh looks incomplete or out of order:");
        foreach (var i in src.RefreshIssues) Console.Error.WriteLine("  - " + i);
        Console.Error.WriteLine("Show the human the refresh checklist. If they say to use what's there, run again without --check.");
        return 21;
    }
    Console.Error.WriteLine("STATUS 10: summary is " + (current is null ? "missing" : "out of date") + ". Run again without --check, then read it.");
    return 10;
}

foreach (var i in src.RefreshIssues) Console.Error.WriteLine("WARNING: " + i);
Directory.CreateDirectory(Path.GetDirectoryName(outFile)!);
if (isCurrent) Console.Error.WriteLine("Unchanged.");
else { File.WriteAllBytes(outFile, bytes); Console.Error.WriteLine($"Written (~{text.Length / 4:N0} tokens)."); }
if (text.Length / 4 > Summary.TokenBudget) Console.Error.WriteLine($"Note: over the ~{Summary.TokenBudget:N0} token target.");
Console.WriteLine(outFile);
return 0;

static class Tool { public const string Version = "0.10.0"; }

static class Paths
{
    public static string? GitRoot(string dir)
    {
        for (var d = new DirectoryInfo(dir); d is not null; d = d.Parent)
            if (Directory.Exists(Path.Combine(d.FullName, ".git")) || File.Exists(Path.Combine(d.FullName, ".git"))) return d.FullName;
        return null;
    }

    public static string Rel(string from, string to)
    {
        var r = Path.GetRelativePath(from, to).Replace('\\', '/');
        return r == "." ? "" : r;
    }

    public static string Marker(string relApp) => $"<!-- 2sxc-app: {(relApp == "" ? "." : relApp)} -->";

    // One file per app in <project>/.ai/2sxc. Found by the marker on its first line, so two apps
    // with the same folder name (e.g. "Content" in two portals) get separate files.
    public static string SummaryFile(string project, string relApp, string appName)
    {
        var dir = Path.Combine(project, ".ai", "2sxc");
        var marker = Marker(relApp);
        if (Directory.Exists(dir))
            foreach (var f in Directory.EnumerateFiles(dir, "*.md").Order(StringComparer.Ordinal))
                if (FirstLine(f) == marker) return f;
        var safe = Regex.Replace(appName, @"[^\w.-]+", "-").Trim('-');
        if (safe == "") safe = "app";
        var plain = Path.Combine(dir, safe + ".md");
        if (!File.Exists(plain)) return plain;
        var hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(relApp)))[..6].ToLowerInvariant();
        return Path.Combine(dir, $"{safe}-{hash}.md");
    }

    static string? FirstLine(string f)
    {
        using var r = new StreamReader(f);
        return r.ReadLine();
    }
}

record Field(string Name, string EavType, bool IsTitle, string InputType, string[] Dropdown);
record ContentType(string StaticName, string Name, string Scope, List<Field> Fields, int Items);
record Prop(string Type, string Name);
record Model(string Class, string Namespace, string Base, string Group, List<Prop> Props);
record View(string Name, string Path, string ContentType, bool Hidden, bool List);
record GenRun(string Kind, string Generator, string Version, DateTimeOffset When);

class AppSources
{
    public List<string> Missing { get; } = [];
    public List<string> RefreshIssues { get; } = [];
    public string ModuleVersion = "?";
    public DateTimeOffset? ExportDate;
    public List<ContentType> Types { get; } = [];
    public List<Model> Models { get; } = [];
    public List<View> Views { get; } = [];
    public List<string> Queries { get; } = [];
    public List<string> Editions { get; } = [];
    public Dictionary<string, GenRun> LastRun { get; } = [];
    public List<(string Class, string Base, string Generator)> BaseClasses { get; } = [];
    public List<(string File, string Types)> HandWritten { get; } = [];
    public List<string> OtherViews { get; } = [];

    static readonly string[] SkipDirs = ["bs3", "bs4", "bs5", "node_modules", "dist", "App_Data", "AppCode", "bin", "obj"];

    public static AppSources Load(string root)
    {
        var s = new AppSources();
        var appXml = Path.Combine(root, "App_Data", "app.xml");
        var appCode = Path.Combine(root, "AppCode");
        if (!File.Exists(appXml)) s.Missing.Add("App_Data/app.xml");
        var generated = Directory.Exists(appCode)
            ? Directory.EnumerateFiles(appCode, "*.Generated.cs", SearchOption.AllDirectories).Order(StringComparer.Ordinal).ToList()
            : [];
        if (!Directory.Exists(appCode)) s.Missing.Add("AppCode/");
        else if (!generated.Any(f => Norm(Path.GetRelativePath(appCode, f)).Contains("Data/"))) s.Missing.Add("AppCode/**/Data/*.Generated.cs");
        if (s.Missing.Count > 0) return s;

        s.LoadAppXml(appXml);
        s.LoadAppJson(Path.Combine(root, "App_Data", "app.json"));
        s.LoadLog(Path.Combine(appCode, "code-generator.log"));
        foreach (var f in generated) s.LoadGenerated(appCode, f);
        foreach (var f in Directory.EnumerateFiles(appCode, "*.cs", SearchOption.AllDirectories).Order(StringComparer.Ordinal))
            if (!f.EndsWith(".Generated.cs", StringComparison.OrdinalIgnoreCase)) s.LoadHandWritten(appCode, f);
        s.LoadViewFiles(root);
        s.CheckRefresh();
        return s;
    }

    static string Norm(string p) => p.Replace('\\', '/');
    static string Val(XElement e, string key) => e.Elements("Value").FirstOrDefault(v => (string?)v.Attribute("Key") == key)?.Attribute("Value")?.Value ?? "";

    void LoadAppXml(string file)
    {
        var root = XDocument.Load(file).Root!;
        ModuleVersion = (string?)root.Attribute("ModuleVersion") ?? "?";
        if (DateTimeOffset.TryParse((string?)root.Attribute("ExportDate"), CultureInfo.InvariantCulture, DateTimeStyles.None, out var ed)) ExportDate = ed;

        var entities = root.Element("Entities")?.Elements("Entity").ToList() ?? [];
        var counts = entities.Where(e => (string?)e.Attribute("AssignmentObjectType") == "Default")
            .GroupBy(e => (string?)e.Attribute("AttributeSetStaticName") ?? "").ToDictionary(g => g.Key, g => g.Count());

        foreach (var set in root.Element("AttributeSets")?.Elements("AttributeSet") ?? [])
        {
            var fields = new List<Field>();
            foreach (var a in set.Element("Attributes")?.Elements("Attribute") ?? [])
            {
                if ((string?)a.Attribute("Type") == "Empty") continue; // UI group headings, not data
                var meta = a.Elements("Entity").ToList();
                var all = meta.FirstOrDefault(m => (string?)m.Attribute("AttributeSetStaticName") == "@All");
                var input = all is null ? "" : Val(all, "InputType");
                var dd = meta.Select(m => Val(m, "DropdownValues")).FirstOrDefault(v => v != "") ?? "";
                var keys = dd.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                    .Select(l => l.Split(':')[0].Trim()).Where(k => k != "").Distinct().ToArray();
                fields.Add(new((string?)a.Attribute("StaticName") ?? "?", (string?)a.Attribute("Type") ?? "?",
                    (string?)a.Attribute("IsTitle") == "true", input, keys));
            }
            var sn = (string?)set.Attribute("StaticName") ?? "";
            Types.Add(new(sn, (string?)set.Attribute("Name") ?? sn, (string?)set.Attribute("Scope") ?? "", fields, counts.GetValueOrDefault(sn)));
        }

        var typeNames = Types.ToDictionary(t => t.StaticName, t => t.Name);
        foreach (var e in entities)
        {
            var set = (string?)e.Attribute("AttributeSetStaticName");
            if (set == "2SexyContent-Template")
            {
                var ct = Val(e, "ContentTypeStaticName");
                Views.Add(new(Val(e, "Name"), Val(e, "Path"), ct == "" ? "" : typeNames.GetValueOrDefault(ct, "type from an extension or shared app"),
                    Val(e, "IsHidden") == "True", Val(e, "UseForList") == "True"));
            }
            else if (set == "DataPipeline" && Val(e, "Name") is { Length: > 0 } q) Queries.Add(q);
        }
    }

    void LoadAppJson(string file)
    {
        if (!File.Exists(file)) return;
        // JSONC with comments; only the edition names are needed.
        var json = Regex.Replace(File.ReadAllText(file), @"^\s*//.*$|/\*[\s\S]*?\*/", "", RegexOptions.Multiline);
        try
        {
            using var doc = System.Text.Json.JsonDocument.Parse(json, new() { AllowTrailingCommas = true, CommentHandling = System.Text.Json.JsonCommentHandling.Skip });
            if (doc.RootElement.TryGetProperty("editions", out var eds))
                foreach (var p in eds.EnumerateObject()) if (p.Name != "") Editions.Add(p.Name);
        }
        catch (System.Text.Json.JsonException) { /* optional file */ }
    }

    // Lines like: 2026-12-19 08:16:36Z: Code generated. Generator: RazorViewsGenerator v21.07.00 ...
    // The "Z" is written although the time is the server's local time (it matches the "DateTime = ..."
    // in the same line), so it is read as local time in the App-State export's offset.
    static readonly Regex LogLine = new(@"^(\d{4}-\d\d-\d\d \d\d:\d\d:\d\d)Z?: Code generated\. Generator: (\w+) v([\d.]+)", RegexOptions.Multiline);

    void LoadLog(string file)
    {
        if (!File.Exists(file)) return;
        var offset = ExportDate?.Offset ?? TimeSpan.Zero;
        foreach (Match m in LogLine.Matches(File.ReadAllText(file)))
        {
            var when = new DateTimeOffset(DateTime.ParseExact(m.Groups[1].Value, "yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture), offset);
            var run = new GenRun(Kind(m.Groups[2].Value), m.Groups[2].Value, m.Groups[3].Value, when);
            if (!LastRun.TryGetValue(run.Kind, out var prev) || prev.When <= when) LastRun[run.Kind] = run;
        }
    }

    // Generator names change between versions (CSharpDataModelsGenerator -> CSharpTypedDataModelsGenerator).
    static string Kind(string generator) =>
        generator.Contains("DataModels") ? "data" : generator.Contains("RazorViews") ? "views" : generator.Contains("WebApi") ? "webapi" : generator;

    static readonly Regex Ns = new(@"^\s*namespace\s+([\w.]+)", RegexOptions.Multiline);
    static readonly Regex ClassDecl = new(@"^\s*public\s+(?:abstract\s+|partial\s+|sealed\s+|static\s+)*class\s+(\w+)(<\w+>)?\s*:\s*([\w.<>, ]+?)\s*$", RegexOptions.Multiline);
    static readonly Regex PropDecl = new(@"^\s*public\s+(?:new\s+)?([\w.]+(?:<[\w.<>, ]+>)?\??)\s+(\w+)\s*=>", RegexOptions.Multiline);
    static readonly Regex GenHeader = new(@"^//\s*Generator:\s*(\w+)", RegexOptions.Multiline);

    void LoadGenerated(string appCode, string file)
    {
        var rel = Norm(Path.GetRelativePath(appCode, file));
        var code = File.ReadAllText(file);
        var gen = GenHeader.Match(code) is { Success: true } g ? g.Groups[1].Value : "";
        var group = Regex.Match(rel, @"^Extensions/([^/]+)/") is { Success: true } x ? x.Groups[1].Value : "";
        var decls = ClassDecl.Matches(code).Cast<Match>().ToList();
        if (rel.Contains("Data/") && Kind(gen) == "data")
        {
            // public partial class Rental: AutoGenerated.ZAutoGenRental  +  public abstract class ZAutoGenRental: Custom.Data.CustomItem
            var nsName = Ns.Match(code) is { Success: true } n ? n.Groups[1].Value : "";
            var outer = decls.FirstOrDefault(d => !d.Groups[1].Value.StartsWith("ZAutoGen"));
            var inner = decls.FirstOrDefault(d => d.Groups[1].Value.StartsWith("ZAutoGen"));
            if (outer is null) return;
            var props = PropDecl.Matches(code).Select(m => new Prop(m.Groups[1].Value, m.Groups[2].Value)).ToList();
            Models.Add(new(outer.Groups[1].Value, nsName, Short(inner?.Groups[3].Value ?? outer.Groups[3].Value), group, props));
        }
        else
        {
            foreach (var d in decls)
                BaseClasses.Add((Ns.Match(code).Groups[1].Value + "." + d.Groups[1].Value + d.Groups[2].Value, d.Groups[3].Value.Trim(), gen));
        }
    }

    static string Short(string type) => type.Replace("Custom.Data.", "").Replace("AppCode.", "");

    static readonly Regex TypeDecl = new(@"^\s*(?:public|internal)\s+(?:static\s+|abstract\s+|sealed\s+|partial\s+)*(?:class|interface|record|enum|struct)\s+(\w+)", RegexOptions.Multiline);

    void LoadHandWritten(string appCode, string file)
    {
        var names = TypeDecl.Matches(File.ReadAllText(file)).Select(m => m.Groups[1].Value).Distinct().ToList();
        HandWritten.Add(("AppCode/" + Norm(Path.GetRelativePath(appCode, file)), string.Join(", ", names)));
    }

    void LoadViewFiles(string root)
    {
        var registered = Views.Select(v => Norm(v.Path)).ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var f in Directory.EnumerateFiles(root, "*.cshtml", SearchOption.AllDirectories))
        {
            var rel = Norm(Path.GetRelativePath(root, f));
            var parts = rel.Split('/');
            if (parts[..^1].Any(p => p.StartsWith('.') || SkipDirs.Contains(p, StringComparer.OrdinalIgnoreCase))) continue;
            if (!registered.Contains(rel)) OtherViews.Add(rel);
        }
        OtherViews.Sort(StringComparer.Ordinal);
    }

    void CheckRefresh()
    {
        if (ExportDate is null) RefreshIssues.Add("App_Data/app.xml has no ExportDate; was App-State 'Save State' used?");
        foreach (var (kind, label) in new[] { ("data", "Data / Copilot"), ("views", "Views / Copilot") })
        {
            if (!LastRun.TryGetValue(kind, out var run)) RefreshIssues.Add($"AppCode/code-generator.log has no run for {label} 'Generate Code'.");
            else if (ExportDate is { } ed && ed < run.When)
                RefreshIssues.Add(FormattableString.Invariant($"App-State was saved ({ed:yyyy-MM-dd HH:mm}) before the last {label} 'Generate Code' ({run.When:yyyy-MM-dd HH:mm}); 'Save State' must come last."));
        }
        // The Web API generator does not write to code-generator.log; only its file shows it ran.
        if (!BaseClasses.Any(b => Kind(b.Generator) == "webapi"))
            RefreshIssues.Add("No AppCode/Api/*.Generated.cs from the WebApiGenerator; was Web API / Copilot 'Generate Code' used?");
    }
}

static class Summary
{
    public const int TokenBudget = 4000;
    const int MaxDropdown = 8;

    public static string Render(AppSources s, string relApp, string appName)
    {
        var sb = new StringBuilder();
        void L(string line = "") => sb.Append(line).Append('\n');

        L(Paths.Marker(relApp));
        L($"<!-- Generated by 2sxc-docs-4ai app-summary.cs v{Tool.Version}. Do not edit: re-run it (see the 2sxc-docs skill). -->");
        L($"# 2sxc app: {appName}");
        L();
        var platform = Regex.Match(relApp, @"(?:^|/)Portals/(\d+)/2sxc/") is { Success: true } p ? $" (DNN, portal {p.Groups[1].Value})"
            : relApp.Contains("/Tenants/", StringComparison.Ordinal) ? " (Oqtane)" : "";
        L($"- Folder: `{(relApp == "" ? "." : relApp)}`{platform}");
        L($"- 2sxc {s.ModuleVersion}; App-State saved {(s.ExportDate is { } ed ? ed.ToString("yyyy-MM-dd HH:mm zzz", CultureInfo.InvariantCulture) : "unknown")}");
        var runs = s.LastRun.Values.Where(r => r.Kind is "data" or "views").OrderBy(r => r.Kind, StringComparer.Ordinal)
            .Select(r => FormattableString.Invariant($"{r.Kind} {r.When:yyyy-MM-dd HH:mm} ({r.Generator} v{r.Version})"));
        L($"- Copilot generated: {string.Join("; ", runs.DefaultIfEmpty("no runs logged"))}");
        if (s.Editions.Count > 0) L($"- Editions: {string.Join(", ", s.Editions)}");
        foreach (var i in s.RefreshIssues) L($"- WARNING: {i}");
        L();
        L("Use these names in code. Typed models live in `AppCode.Data`; never edit `*.Generated.cs`, extend the `partial` class in a separate file instead.");
        L("For 2sxc APIs read the 2sxc-docs skill's `core.md`. Raw sources: `App_Data/app.xml` (large, search it, don't read it whole), `AppCode/`.");

        if (s.BaseClasses.Count > 0)
        {
            L();
            L("## Generated base classes");
            L();
            foreach (var b in s.BaseClasses.OrderBy(b => b.Class, StringComparer.Ordinal))
                L($"- `{b.Class}` : `{b.Base}`");
            L();
            var hints = new List<string>();
            if (s.BaseClasses.Any(b => b.Class == "AppCode.Razor.AppRazor")) hints.Add("Razor views: `@inherits AppCode.Razor.AppRazor` (or `AppRazor<TModel>`).");
            if (s.BaseClasses.Any(b => b.Class == "AppCode.Api.ControllerBase")) hints.Add("Web API controllers: inherit `AppCode.Api.ControllerBase`.");
            if (hints.Count > 0) L(string.Join(" ", hints) + " These give a typed `App` (`App.Settings`, `App.Resources`).");
        }

        var models = s.Models.ToDictionary(m => (m.Group, m.Class));
        var used = new HashSet<(string, string)>();
        var appTypes = s.Types.Where(t => t.Scope != "System.App").OrderBy(t => t.Name, StringComparer.Ordinal).ToList();

        L();
        L("## Content types");
        L();
        L("Legend: `*` title field; `[a|b]` dropdown values; `url(+File,+Folder)` = Url string plus `IFile`/`IFolder` properties.");
        foreach (var t in appTypes)
        {
            var cls = Regex.Replace(t.Name, @"[^\w]", "");
            models.TryGetValue(("", cls), out var model);
            if (model is not null) used.Add(("", cls));
            L();
            L($"### {t.Name}{(model is null ? "" : $" -> `{model.Namespace}.{model.Class}` : {model.Base}")}");
            var views = s.Views.Where(v => v.ContentType == t.Name).Select(ViewRef).ToList();
            L($"Items: {t.Items}{(views.Count > 0 ? "; views: " + string.Join(", ", views) : "")}" + (model is null ? "; NO generated model (regenerate Data / Copilot)" : ""));
            L(Fields(model?.Props, t.Fields));
        }

        var settings = s.Models.Where(m => m.Group == "" && m.Class is "AppSettings" or "AppResources").OrderBy(m => m.Class, StringComparer.Ordinal).ToList();
        foreach (var m in settings) used.Add(("", m.Class));
        if (settings.Count > 0)
        {
            L();
            L("## App settings and resources");
            foreach (var m in settings)
            {
                L();
                L($"### `App.{m.Class.Replace("App", "")}` -> `{m.Namespace}.{m.Class}`");
                L(Fields(m.Props, []));
            }
        }

        foreach (var g in s.Models.Where(m => !used.Contains((m.Group, m.Class))).GroupBy(m => m.Group).OrderBy(g => g.Key, StringComparer.Ordinal))
        {
            L();
            L(g.Key == "" ? "## Other generated models" : $"## Extension `{g.Key}` models");
            foreach (var m in g.OrderBy(m => m.Class, StringComparer.Ordinal))
            {
                L();
                L($"### `{m.Namespace}.{m.Class}` : {m.Base}");
                L(Fields(m.Props, []));
            }
        }

        var otherViews = s.Views.Where(v => v.ContentType == "" || !appTypes.Any(t => t.Name == v.ContentType)).ToList();
        if (otherViews.Count > 0 || s.OtherViews.Count > 0)
        {
            L();
            L("## Other views and Razor files");
            L();
            foreach (var v in otherViews.OrderBy(v => v.Path, StringComparer.Ordinal))
                L($"- {ViewRef(v)}{(v.ContentType == "" ? "" : $" ({v.ContentType})")}");
            if (s.OtherViews.Count > 0) L($"- Not registered as views (partials, components): {string.Join(", ", s.OtherViews.Select(v => $"`{v}`"))}");
        }

        if (s.Queries.Count > 0)
        {
            L();
            L("## Queries");
            L();
            L(string.Join(", ", s.Queries.Distinct().Order(StringComparer.Ordinal).Select(q => $"`{q}`")));
        }

        if (s.HandWritten.Count > 0)
        {
            L();
            L("## Hand-written AppCode");
            L();
            foreach (var (file, types) in s.HandWritten)
                L($"- `{file}`{(types == "" ? "" : $": {types}")}");
        }
        return sb.ToString();
    }

    static string ViewRef(View v) => $"{v.Name} (`{v.Path}`{(v.List ? ", list" : "")}{(v.Hidden ? ", hidden" : "")})";

    static string Fields(List<Prop>? props, List<Field> fields)
    {
        var byName = fields.ToDictionary(f => f.Name, StringComparer.Ordinal);
        var parts = new List<string>();
        if (props is not null && props.Count > 0)
        {
            var names = props.Select(p => p.Name).ToHashSet(StringComparer.Ordinal);
            foreach (var p in props)
            {
                // Collapse X (Url) + XFile (IFile) + XFolder (IFolder) into one entry.
                if ((p.Type == "IFile" && p.Name.EndsWith("File") && names.Contains(p.Name[..^4]))
                    || (p.Type == "IFolder" && p.Name.EndsWith("Folder") && names.Contains(p.Name[..^6]))) continue;
                var type = p.Type;
                if (names.Contains(p.Name + "File") && names.Contains(p.Name + "Folder")) type = "url(+File,+Folder)";
                parts.Add(Entry(p.Name, type, byName.GetValueOrDefault(p.Name)));
            }
            foreach (var f in fields.Where(f => !names.Contains(f.Name)))
                parts.Add(Entry(f.Name, $"{f.EavType}?", f) + " (not in model)");
        }
        else parts.AddRange(fields.Select(f => Entry(f.Name, f.EavType + (f.InputType is "" ? "" : "/" + f.InputType), f)));
        return parts.Count == 0 ? "(no fields)" : "Fields: " + string.Join(", ", parts);
    }

    static string Entry(string name, string type, Field? f)
    {
        var dd = f is { Dropdown.Length: > 0 }
            ? " [" + string.Join("|", f.Dropdown.Take(MaxDropdown)) + (f.Dropdown.Length > MaxDropdown ? "|…" : "") + "]" : "";
        return $"{name}{(f?.IsTitle == true ? "*" : "")} {type}{dd}";
    }
}
