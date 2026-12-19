#!/usr/bin/env dotnet
// 2sxc-docs-4ai - https://github.com/Accuraty/2sxc-docs-4ai - MIT License
// Tests app-summary.cs and install-skill.cs end to end, through their command lines.
//
//   dotnet run tests/run.cs              run all tests
//   dotnet run tests/run.cs -- --update  rewrite the golden summary after an intended change
//
// Fixtures are synthetic (tests/fixtures). Never copy a real app's App_Data here: it holds client content.
#:property PublishAot=false
#:property Nullable=enable

using System.Diagnostics;
using System.Text.RegularExpressions;

var testsDir = AppContext.GetData("EntryPointFileDirectoryPath") as string ?? Environment.CurrentDirectory;
var repo = Path.GetFullPath(Path.Combine(testsDir, ".."));
var fixture = Path.Combine(testsDir, "fixtures", "app");
var golden = Path.Combine(testsDir, "golden", "Demo.md");
var update = args.Contains("--update");
var temp = Path.Combine(Path.GetTempPath(), "2sxc-docs-4ai-tests-" + Guid.NewGuid().ToString("N")[..8]);
var failures = new List<string>();
var count = 0;

void Check(string name, bool ok, string detail = "")
{
    count++;
    Console.WriteLine($"{(ok ? "PASS" : "FAIL")}  {name}{(ok || detail == "" ? "" : "\n      " + detail.Replace("\n", "\n      "))}");
    if (!ok) failures.Add(name);
}

(int Code, string Out) Run(string script, params string[] a)
{
    var psi = new ProcessStartInfo("dotnet") { RedirectStandardOutput = true, RedirectStandardError = true, WorkingDirectory = repo };
    foreach (var x in new[] { "run", Path.Combine(repo, script), "--" }.Concat(a)) psi.ArgumentList.Add(x);
    using var p = Process.Start(psi)!;
    var stdout = p.StandardOutput.ReadToEndAsync();
    var stderr = p.StandardError.ReadToEndAsync();
    p.WaitForExit();
    return (p.ExitCode, stdout.Result + stderr.Result);
}

// A fresh copy of the fixture as its own "project" (a .git folder marks the project root).
string NewProject(string name)
{
    var dir = Path.Combine(temp, name);
    CopyDir(fixture, dir);
    Directory.CreateDirectory(Path.Combine(dir, ".git"));
    return dir;
}

static void CopyDir(string from, string to)
{
    foreach (var d in Directory.EnumerateDirectories(from, "*", SearchOption.AllDirectories))
        Directory.CreateDirectory(Path.Combine(to, Path.GetRelativePath(from, d)));
    Directory.CreateDirectory(to);
    foreach (var f in Directory.EnumerateFiles(from, "*", SearchOption.AllDirectories))
        File.Copy(f, Path.Combine(to, Path.GetRelativePath(from, f)), true);
}

static string Demo(string project, string portal = "0") => Path.Combine(project, "Portals", portal, "2sxc", "Demo");
static string SummaryPath(string project, string file = "Demo.md") => Path.Combine(project, ".ai", "2sxc", file);
static void Edit(string file, string from, string to)
{
    var text = File.ReadAllText(file);
    if (!text.Contains(from)) throw new Exception($"Fixture edit failed: '{from}' not in {file}");
    File.WriteAllText(file, text.Replace(from, to));
}

try
{
    Console.WriteLine("app-summary.cs");

    // Fresh folders, no summary yet -> 10; write -> 0 and matches the golden file; rerun -> identical; check -> 0.
    {
        var p = NewProject("fresh");
        var r = Run("app-summary.cs", Demo(p), "--check");
        Check("fresh app, no summary: --check exits 10", r.Code == 10, r.Out);
        r = Run("app-summary.cs", Demo(p));
        Check("write exits 0 and creates .ai/2sxc/Demo.md", r.Code == 0 && File.Exists(SummaryPath(p)), r.Out);
        var text = File.ReadAllText(SummaryPath(p));
        if (update) { Directory.CreateDirectory(Path.GetDirectoryName(golden)!); File.WriteAllText(golden, text); Console.WriteLine("      golden updated"); }
        var expected = File.Exists(golden) ? File.ReadAllText(golden).ReplaceLineEndings("\n") : "";
        Check("summary matches tests/golden/Demo.md", text == expected, "run with -- --update if the change is intended");
        var bytes = File.ReadAllBytes(SummaryPath(p));
        r = Run("app-summary.cs", Demo(p));
        Check("rerun is byte-identical", r.Code == 0 && r.Out.Contains("Unchanged.") && bytes.SequenceEqual(File.ReadAllBytes(SummaryPath(p))), r.Out);
        r = Run("app-summary.cs", Demo(p), "--check");
        Check("--check after write exits 0", r.Code == 0, r.Out);
        Check("summary has no client-person names from headers", !text.Contains("Sample User"));
        Check("summary has no content values", !text.Contains("Sample book"));
        Check("summary stays within the token budget", text.Length / 4 <= 4000);

        // A changed content type makes it stale -> 10 -> write picks up the new field.
        Edit(Path.Combine(Demo(p), "App_Data", "app.xml"), "<Attribute StaticName=\"Isbn\"", "<Attribute StaticName=\"Subtitle\" Type=\"String\" IsTitle=\"false\" />\n        <Attribute StaticName=\"Isbn\"");
        r = Run("app-summary.cs", Demo(p), "--check");
        Check("changed app.xml: --check exits 10", r.Code == 10, r.Out);
        Run("app-summary.cs", Demo(p));
        Check("rewrite includes the new field", File.ReadAllText(SummaryPath(p)).Contains("Subtitle String? (not in model)"));

        // Same text with a BOM is not byte-identical, so it is out of date.
        File.WriteAllBytes(SummaryPath(p), [0xEF, 0xBB, 0xBF, .. File.ReadAllBytes(SummaryPath(p))]);
        r = Run("app-summary.cs", Demo(p), "--check");
        Check("BOM-prefixed summary: --check exits 10", r.Code == 10, r.Out);
        Run("app-summary.cs", Demo(p));

        // A hand-edited summary counts as out of date.
        File.AppendAllText(SummaryPath(p), "hand edit\n");
        r = Run("app-summary.cs", Demo(p), "--check");
        Check("hand-edited summary: --check exits 10", r.Code == 10, r.Out);
    }

    // Missing App_Data -> 20 for check and write; nothing written.
    {
        var p = NewProject("missing");
        Directory.Delete(Path.Combine(Demo(p), "App_Data"), true);
        var r = Run("app-summary.cs", Demo(p), "--check");
        Check("missing App_Data: --check exits 20", r.Code == 20 && r.Out.Contains("App_Data/app.xml"), r.Out);
        r = Run("app-summary.cs", Demo(p));
        Check("missing App_Data: write exits 20 and writes nothing", r.Code == 20 && !File.Exists(SummaryPath(p)), r.Out);
    }

    // Missing generated models -> 20.
    {
        var p = NewProject("nogen");
        foreach (var f in Directory.EnumerateFiles(Path.Combine(Demo(p), "AppCode"), "*.Generated.cs", SearchOption.AllDirectories)) File.Delete(f);
        var r = Run("app-summary.cs", Demo(p), "--check");
        Check("no *.Generated.cs: --check exits 20", r.Code == 20, r.Out);
    }

    // Save State before Generate Code -> 21; "use what's there" writes with a warning; then current -> 0.
    {
        var p = NewProject("order");
        Edit(Path.Combine(Demo(p), "App_Data", "app.xml"), "ExportDate=\"2026-12-01T10:30:00", "ExportDate=\"2026-12-01T09:30:00");
        var r = Run("app-summary.cs", Demo(p), "--check");
        Check("Save State before Generate Code: --check exits 21", r.Code == 21 && r.Out.Contains("'Save State' must come last"), r.Out);
        r = Run("app-summary.cs", Demo(p));
        Check("write anyway exits 0 and records the warning", r.Code == 0 && File.ReadAllText(SummaryPath(p)).Contains("- WARNING: App-State was saved"), r.Out);
        r = Run("app-summary.cs", Demo(p), "--check");
        Check("accepted summary: --check exits 0 (no nagging)", r.Code == 0, r.Out);
    }

    // No Web API generated file -> 21.
    {
        var p = NewProject("nowebapi");
        Directory.Delete(Path.Combine(Demo(p), "AppCode", "Api"), true);
        var r = Run("app-summary.cs", Demo(p), "--check");
        Check("no WebApiGenerator file: --check exits 21", r.Code == 21 && r.Out.Contains("Web API"), r.Out);
    }

    // Two apps with the same folder name get separate summaries, each found again by --check.
    {
        var p = NewProject("twins");
        CopyDir(Demo(p), Demo(p, "1"));
        Run("app-summary.cs", Demo(p));
        var r = Run("app-summary.cs", Demo(p, "1"));
        var files = Directory.GetFiles(Path.Combine(p, ".ai", "2sxc"), "*.md").Select(Path.GetFileName).Order().ToList();
        Check("same-name apps: two summary files", files.Count == 2 && files.Contains("Demo.md") && files.Any(f => Regex.IsMatch(f!, @"^Demo-[0-9a-f]{6}\.md$")), string.Join(", ", files) + "\n" + r.Out);
        var c0 = Run("app-summary.cs", Demo(p), "--check").Code;
        var c1 = Run("app-summary.cs", Demo(p, "1"), "--check").Code;
        Check("same-name apps: each --check exits 0", c0 == 0 && c1 == 0, $"{c0} {c1}");
    }

    // Bad arguments -> 2.
    {
        var r = Run("app-summary.cs", Path.Combine(temp, "does-not-exist"));
        Check("missing app folder exits 2", r.Code == 2, r.Out);
    }

    Console.WriteLine("install-skill.cs");
    {
        var a = Path.Combine(temp, "skills-a");
        var b = Path.Combine(temp, "skills-b");
        var r = Run("install-skill.cs", "--target", a, "--target", b, "--check");
        Check("check before install exits 1 (missing)", r.Code == 1 && r.Out.Contains("missing"), r.Out);
        r = Run("install-skill.cs", "--target", a, "--target", b);
        Check("install creates both targets", r.Code == 0 && Regex.Matches(r.Out, "^created", RegexOptions.Multiline).Count == 2, r.Out);
        var skill = File.ReadAllText(Path.Combine(a, "2sxc-docs", "SKILL.md"));
        var repoFwd = repo.Replace('\\', '/').TrimEnd('/');
        Check("paths are filled in", !skill.Contains("DOCS_ROOT") && !skill.Contains("TOOL_ROOT") && skill.Contains(repoFwd + "/app-summary.cs"));
        Check("references are installed", File.Exists(Path.Combine(a, "2sxc-docs", "references", "first-use.md")));
        r = Run("install-skill.cs", "--target", a, "--target", b);
        Check("reinstall reports unchanged", r.Code == 0 && Regex.Matches(r.Out, "^unchanged", RegexOptions.Multiline).Count == 2, r.Out);
        File.AppendAllText(Path.Combine(b, "2sxc-docs", "SKILL.md"), "local edit\n");
        File.WriteAllText(Path.Combine(b, "2sxc-docs", "stale.md"), "old file");
        r = Run("install-skill.cs", "--target", a, "--target", b, "--check");
        Check("check finds the edited copy and the extra file", r.Code == 1 && r.Out.Contains("out of date (SKILL.md, stale.md)"), r.Out);
        r = Run("install-skill.cs", "--target", a, "--target", b);
        Check("install repairs it", r.Code == 0 && !File.Exists(Path.Combine(b, "2sxc-docs", "stale.md")) && Run("install-skill.cs", "--target", a, "--target", b, "--check").Code == 0, r.Out);
        var other = Path.Combine(temp, "skills-c", "2sxc-docs");
        Directory.CreateDirectory(other);
        File.WriteAllText(Path.Combine(other, "SKILL.md"), "---\nname: something-else\n---\n");
        r = Run("install-skill.cs", "--target", a, "--target", Path.Combine(temp, "skills-c"));
        Check("install refuses to overwrite a foreign skill folder", r.Code == 1 && r.Out.Contains("skipped (not this skill)") && File.ReadAllText(Path.Combine(other, "SKILL.md")).Contains("something-else"), r.Out);
        r = Run("install-skill.cs", "--target", a, "--check", "--uninstall");
        Check("--check with --uninstall is rejected and deletes nothing", r.Code == 2 && File.Exists(Path.Combine(a, "2sxc-docs", "SKILL.md")), r.Out);
        foreach (var (name, body) in new[] { ("custom", "---\nname: 2sxc-docs-custom\n---\n"), ("body", "---\nname: other\n---\nname: 2sxc-docs\n"), ("spaces", "---\nname: other\n---  \nname: 2sxc-docs\n---\n"), ("unclosed", "---\nname: other\n\nname: 2sxc-docs\n"), ("two-names", "---\nname: other\nname: 2sxc-docs\n---\n") })
        {
            var d = Path.Combine(temp, "skills-" + name, "2sxc-docs");
            Directory.CreateDirectory(d);
            File.WriteAllText(Path.Combine(d, "SKILL.md"), body);
            File.WriteAllText(Path.Combine(d, "keep.md"), "theirs");
            r = Run("install-skill.cs", "--target", Path.Combine(temp, "skills-" + name));
            Check($"install leaves a look-alike skill alone ({name})", r.Code == 1 && File.Exists(Path.Combine(d, "keep.md")) && File.ReadAllText(Path.Combine(d, "SKILL.md")) == body, r.Out);
        }
        // Uses read-only --check so a regression can't touch the real skill folders.
        r = Run("install-skill.cs", "--check", "--target");
        Check("trailing --target is rejected (no fallback to the real folders)", r.Code == 2, r.Out);
        r = Run("install-skill.cs", "--target", a, "--target", Path.Combine(temp, "skills-c"), "--uninstall");
        Check("uninstall removes ours, refuses a foreign folder", r.Code == 1 && !Directory.Exists(Path.Combine(a, "2sxc-docs")) && Directory.Exists(other), r.Out);
    }
}
finally
{
    try { Directory.Delete(temp, true); } catch (IOException) { }
}

Console.WriteLine();
Console.WriteLine(failures.Count == 0 ? $"All {count} checks passed." : $"{failures.Count} of {count} checks FAILED: {string.Join("; ", failures)}");
return failures.Count == 0 ? 0 : 1;
