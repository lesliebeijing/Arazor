using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.RegularExpressions;
using Arazor.Generator;
using Arazor.LanguageServer;
using Arazor.LanguageServer.Server;
using Xunit;

namespace Arazor.Tests;

/// <summary>
/// The grammar that colors .arazor files in the editor (ide/vscode/syntaxes) is JSON full of regular
/// expressions, written by hand and seen by no compiler. A pattern that does not compile, a rule that begins
/// and never ends, or an include of a rule that is not there leaves a file uncolored from a point on, and
/// nothing says so. What can be told without the editor is told here; how a file comes out tokenized is
/// scripts/check-grammar.mjs in the extension.
/// </summary>
public sealed class GrammarTests
{
    private static readonly TimeSpan AMoment = TimeSpan.FromSeconds(5);

    private readonly JsonDocument _grammar = Parse("syntaxes/arazor.tmLanguage.json");
    private readonly JsonDocument _manifest = Parse("package.json");

    private static string Root { get; } = Find(Path.Combine("ide", "vscode", "package.json"));

    private static JsonDocument Parse(string relative) => JsonDocument.Parse(File.ReadAllText(Path.Combine(Root, "ide", "vscode", relative)));

    [Fact]
    public void Every_pattern_compiles_and_names_only_the_groups_it_has()
    {
        var problems = new List<string>();
        foreach (var (where, rule) in Rules(_grammar.RootElement, "$"))
        {
            foreach (var (pattern, captures) in new[] { ("match", "captures"), ("begin", "beginCaptures"), ("end", "endCaptures"), ("while", "") })
            {
                if (!rule.TryGetProperty(pattern, out var text)) continue;
                var regex = new Regex(text.GetString()!, RegexOptions.CultureInvariant, AMoment);
                var groups = regex.GetGroupNumbers().Max();
                // A capture of a group the pattern does not have colors nothing, and says nothing.
                if (captures.Length > 0 && rule.TryGetProperty(captures, out var named))
                {
                    foreach (var capture in named.EnumerateObject())
                    {
                        if (!int.TryParse(capture.Name, out var number) || number > groups)
                            problems.Add($"{where}: {captures} names group {capture.Name}, and {pattern} has {groups}");
                    }
                }
            }
        }
        Assert.True(problems.Count == 0, string.Join(Environment.NewLine, problems));
    }

    [Fact]
    public void Every_rule_that_begins_also_ends()
    {
        var problems = new List<string>();
        foreach (var (where, rule) in Rules(_grammar.RootElement, "$"))
        {
            if (rule.TryGetProperty("begin", out _) && !rule.TryGetProperty("end", out _) && !rule.TryGetProperty("while", out _))
                problems.Add($"{where} begins and never ends");
        }
        Assert.True(problems.Count == 0, string.Join(Environment.NewLine, problems));
    }

    [Fact]
    public void Every_rule_of_the_grammar_that_is_included_is_there()
    {
        var repository = _grammar.RootElement.GetProperty("repository").EnumerateObject().Select(property => property.Name).ToHashSet(StringComparer.Ordinal);
        var problems = new List<string>();
        foreach (var (where, rule) in Rules(_grammar.RootElement, "$"))
        {
            if (!rule.TryGetProperty("include", out var include)) continue;
            var name = include.GetString()!;
            // Of this grammar: "#name". Of the C# grammar: "source.cs#name", looked at in the test after.
            if (name.StartsWith('#') && !repository.Contains(name[1..])) problems.Add($"{where} includes {name}, which is not in the repository");
        }
        Assert.True(problems.Count == 0, string.Join(Environment.NewLine, problems));
    }

    [Fact(SkipUnless = nameof(TheEditorIsInstalled), Skip = "the C# grammar of the editor is not on this machine")]
    public void Every_rule_of_the_editor_s_c_sharp_that_is_included_is_there()
    {
        var repository = JsonDocument.Parse(File.ReadAllText(CsharpGrammar()!)).RootElement.GetProperty("repository").EnumerateObject().Select(property => property.Name).ToHashSet(StringComparer.Ordinal);
        var problems = new List<string>();
        foreach (var (where, rule) in Rules(_grammar.RootElement, "$"))
        {
            if (!rule.TryGetProperty("include", out var include)) continue;
            var name = include.GetString()!;
            if (name.StartsWith("source.cs#", StringComparison.Ordinal) && !repository.Contains(name["source.cs#".Length..]))
                problems.Add($"{where} includes {name}, which the C# grammar of the editor does not have");
        }
        Assert.True(problems.Count == 0, string.Join(Environment.NewLine, problems));
    }

    [Fact]
    public void The_extension_and_the_server_speak_of_the_same_language_and_settings()
    {
        var contributes = _manifest.RootElement.GetProperty("contributes");

        var language = contributes.GetProperty("languages")[0].GetProperty("id").GetString();
        Assert.Equal(ArazorDocuments.Language, language);
        Assert.Equal(language, contributes.GetProperty("grammars")[0].GetProperty("language").GetString());

        var settings = contributes.GetProperty("configuration").GetProperty("properties").EnumerateObject().Select(property => property.Name).ToArray();
        Assert.NotEmpty(settings);
        Assert.All(settings, setting => Assert.StartsWith(Settings.Section + ".", setting, StringComparison.Ordinal));
        Assert.Contains(Settings.Section + ".diagnostics", settings);

        // Typed after one of these, the editor asks for completion at once: the same ones the server is told to.
        var triggers = contributes.GetProperty("languages")[0].GetProperty("completionProvider").GetProperty("triggerCharacters").EnumerateArray();
        Assert.Equal(ArazorSession.CompletionTriggers, triggers.Select(item => item.GetString()));
    }

    [Fact]
    public void The_editor_is_told_that_a_breakpoint_can_be_set_in_an_arazor_file()
    {
        // VS Code only lets a breakpoint be placed in a file whose language an extension declared a breakpoint
        // for (debug.allowBreakpointsEverywhere is the editor-wide way around this). The C# debugger then binds
        // the line by the PDB, where the generator's #line has already put the .arazor file in place of the
        // generated one. The manifest is what makes the gutter accept them. Without it, .cs files take
        // breakpoints and .arazor files do not, though the debugger would have known what to do with them.
        var breakpoints = _manifest.RootElement.GetProperty("contributes").GetProperty("breakpoints");
        Assert.Contains(breakpoints.EnumerateArray(), breakpoint =>
            breakpoint.GetProperty("language").GetString() == ArazorDocuments.Language
            && (!breakpoint.TryGetProperty("enabled", out var enabled) || enabled.GetBoolean()));
    }

    [Fact]
    public void What_the_manifest_points_at_is_there()
    {
        var contributes = _manifest.RootElement.GetProperty("contributes");

        var main = _manifest.RootElement.GetProperty("main").GetString()!;
        Assert.True(File.Exists(InExtension(main)), main);

        var language = contributes.GetProperty("languages")[0];
        Assert.True(File.Exists(InExtension(language.GetProperty("configuration").GetString()!)), "the language configuration");

        var grammar = contributes.GetProperty("grammars")[0];
        Assert.True(File.Exists(InExtension(grammar.GetProperty("path").GetString()!)), "the grammar");
        Assert.Equal(_grammar.RootElement.GetProperty("scopeName").GetString(), grammar.GetProperty("scopeName").GetString());
        // What makes the editor treat the C# in a file as C# (brackets, comments, the region inside a string).
        Assert.Equal("csharp", grammar.GetProperty("embeddedLanguages").GetProperty("source.cs").GetString());
    }

    [Fact]
    public void Nothing_is_wrong_with_the_samples_the_grammar_is_checked_on()
    {
        var samples = Directory.GetFiles(Path.Combine(Root, "ide", "vscode", "scripts", "samples"), "*.arazor");
        Assert.NotEmpty(samples);
        var problems = new List<string>();
        foreach (var sample in samples)
        {
            var diagnostics = ArzFile.Parse(sample, File.ReadAllText(sample), "Arazor.Samples").Diagnostics;
            if (diagnostics.Count > 0) problems.Add(Path.GetFileName(sample) + ": " + string.Join("; ", diagnostics.Select(diagnostic => diagnostic.Id + " " + diagnostic.Message)));
        }
        Assert.True(problems.Count == 0, string.Join(Environment.NewLine, problems));
    }

    // --- where things are ---

    // Where the manifest points at, relative to the extension ("./src/extension.js").
    private static string InExtension(string relative) => Path.Combine(Root, "ide", "vscode", relative[2..]);

    // Public: the runner looks it up by name to know whether the test it is named on is to be skipped.
    public static bool TheEditorIsInstalled => CsharpGrammar() != null;

    /// <summary>The C# grammar that comes with the editor, where the editor keeps it; null where it is not.</summary>
    private static string? CsharpGrammar()
    {
        var inside = Path.Combine("resources", "app", "extensions", "csharp", "syntaxes", "csharp.tmLanguage.json");
        string?[] candidates =
        [
            Environment.GetEnvironmentVariable("VSCODE_CSHARP"),
            Path.Combine("/Applications", "Visual Studio Code.app", "Contents", inside),
            Path.Combine("/usr/share/code", inside),
            Environment.GetEnvironmentVariable("LOCALAPPDATA") is { } local ? Path.Combine(local, "Programs", "Microsoft VS Code", inside) : null,
            Path.Combine(Environment.GetEnvironmentVariable("ProgramFiles") ?? @"C:\Program Files", "Microsoft VS Code", inside),
        ];
        return candidates.FirstOrDefault(File.Exists);
    }

    /// <summary>Every object of a JSON document, with where it is: by the key it is under, or by its place in an array.</summary>
    private static IEnumerable<(string Where, JsonElement Rule)> Rules(JsonElement element, string where)
    {
        if (element.ValueKind == JsonValueKind.Object)
        {
            yield return (where, element);
            foreach (var property in element.EnumerateObject())
                foreach (var rule in Rules(property.Value, $"{where}.{property.Name}")) yield return rule;
        }
        else if (element.ValueKind == JsonValueKind.Array)
        {
            var index = 0;
            foreach (var item in element.EnumerateArray())
                foreach (var rule in Rules(item, $"{where}[{index++}]")) yield return rule;
        }
    }

    private static string Find(string marker)
    {
        for (var directory = new DirectoryInfo(AppContext.BaseDirectory); directory != null; directory = directory.Parent)
        {
            if (File.Exists(Path.Combine(directory.FullName, marker))) return directory.FullName;
        }
        throw new FileNotFoundException(marker, AppContext.BaseDirectory);
    }
}
