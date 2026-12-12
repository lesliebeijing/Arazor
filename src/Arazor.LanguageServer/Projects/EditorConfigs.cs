using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Diagnostics;

namespace Arazor.LanguageServer.Projects;

/// <summary>
/// What the analyzer configuration files of a project say, for the source generators that run in it: the files the
/// build hands the compiler (<c>EditorConfigFiles</c>). The SDK makes one in obj with what MSBuild says
/// (<c>build_property.*</c> for the whole project, <c>build_metadata.*</c> for one additional file each), and a
/// project may bring .editorconfig files of its own.
///
/// The compiler's reading of these files is not to be had from the libraries (it is not public), so this is a small
/// one of the part generators go by: what stands before the first section of a file that says
/// <c>is_global = true</c> is for everything, and a section is an absolute path, a pattern for the name of a file,
/// or a pattern for a path below the folder of the file. As with the compiler, what the section of a file says does
/// not include the global part; that is asked for apart.
/// </summary>
internal sealed class EditorConfigs : AnalyzerConfigOptionsProvider
{
    private readonly ImmutableDictionary<string, string> _global;
    private readonly ImmutableArray<Section> _sections;

    private EditorConfigs(ImmutableDictionary<string, string> global, ImmutableArray<Section> sections)
    {
        _global = global;
        _sections = sections;
    }

    public static EditorConfigs Of(ProjectSnapshot project)
    {
        var global = ImmutableDictionary.CreateBuilder<string, string>(StringComparer.Ordinal);
        var sections = ImmutableArray.CreateBuilder<Section>();
        foreach (var path in project.EditorConfigFiles)
        {
            string[] lines;
            try
            {
                lines = File.ReadAllLines(path);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // A file that cannot be read says nothing.
                continue;
            }
            var folder = Path.GetDirectoryName(path) ?? string.Empty;
            Section? section = null;
            // What stands before the first section is for everything in a file that says so; in any other it is
            // for the editor only.
            var before = ImmutableDictionary.CreateBuilder<string, string>(StringComparer.Ordinal);
            foreach (var raw in lines)
            {
                var line = Text(raw);
                if (line.Length == 0) continue;
                if (line[0] == '[' && line[^1] == ']')
                {
                    section = new Section(line[1..^1].Trim(), folder);
                    sections.Add(section);
                    continue;
                }
                var equal = line.IndexOf('=');
                if (equal < 0) continue;
                var key = line[..equal].Trim();
                if (key.Length == 0) continue;
                var value = line[(equal + 1)..].Trim();
                if (section == null) before[key] = value;
                else section.Options[key] = value;
            }
            if (string.Equals(before.GetValueOrDefault("is_global"), "true", StringComparison.OrdinalIgnoreCase)) global.AddRange(before);
        }
        return new EditorConfigs(global.ToImmutable(), sections.ToImmutable());
    }

    /// <summary>A line as far as it says something: without its comment, which starts at a # that is not escaped.</summary>
    private static string Text(string line)
    {
        line = line.TrimEnd('\r');
        for (var i = 0; i < line.Length; i++)
        {
            if (line[i] != '#') continue;
            var escaped = false;
            for (var j = i - 1; j >= 0 && line[j] == '\\'; j--) escaped = !escaped;
            if (!escaped) line = line[..i];
            break;
        }
        return line.Trim();
    }

    public override AnalyzerConfigOptions GlobalOptions => new Options(_global);

    public override AnalyzerConfigOptions GetOptions(SyntaxTree tree) => For(tree.FilePath);

    public override AnalyzerConfigOptions GetOptions(AdditionalText text) => For(text.Path);

    private AnalyzerConfigOptions For(string path)
    {
        var options = ImmutableDictionary.CreateBuilder<string, string>(StringComparer.Ordinal);
        foreach (var section in _sections)
        {
            if (section.Matches(path)) options.AddRange(section.Options);
        }
        return new Options(options.ToImmutable());
    }

    private sealed class Options(ImmutableDictionary<string, string> values) : AnalyzerConfigOptions
    {
        public override bool TryGetValue(string key, out string value) => values.TryGetValue(key, out value!);
    }

    /// <summary>A <c>[...]</c> part of a file, with what it says of the files it is for.</summary>
    private sealed class Section
    {
        private readonly Regex? _pattern;
        private readonly string? _path;
        private readonly string _folder;
        private readonly bool _byName;

        public Section(string header, string folder)
        {
            _folder = folder;
            // A section may end with [ln1], which changes how * matches, and is not a part of the pattern.
            if (header.EndsWith("[ln1]", StringComparison.OrdinalIgnoreCase)) header = header[..^5].TrimEnd();
            if (Path.IsPathRooted(header))
            {
                _path = Path.GetFullPath(header);
                return;
            }
            var pattern = header.Replace('\\', '/');
            _byName = !pattern.Contains('/');
            _pattern = Glob(pattern);
        }

        /// <summary>What the section says, in the order it says it. Not written to once the files are read.</summary>
        public Dictionary<string, string> Options { get; } = new(StringComparer.Ordinal);

        public bool Matches(string path)
        {
            if (_path != null) return Paths.Comparison.Equals(_path, path);
            if (_byName) return _pattern!.IsMatch(Path.GetFileName(path));
            // A path below the folder of the file.
            return path.Length > _folder.Length + 1 && path.StartsWith(_folder, Paths.Start) && path[_folder.Length] is '/' or '\\' &&
                   _pattern!.IsMatch(path[(_folder.Length + 1)..].Replace('\\', '/'));
        }

        /// <summary>
        /// The pattern of a section as a regular expression: ** is anything (and **/ is any number of folders, none
        /// included), * and ? are anything but a path separator, {a,b} is one of them, [abc] is one of its
        /// characters and [!abc] anything but them.
        /// </summary>
        private static Regex Glob(string pattern)
        {
            var expression = new StringBuilder("^");
            for (var i = 0; i < pattern.Length; i++)
            {
                var c = pattern[i];
                if (c == '*')
                {
                    if (i + 1 < pattern.Length && pattern[i + 1] == '*')
                    {
                        i++;
                        if (i + 1 < pattern.Length && pattern[i + 1] == '/')
                        {
                            i++;
                            expression.Append("(?:.*/)?");
                        }
                        else expression.Append(".*");
                    }
                    else expression.Append("[^/]*");
                }
                else if (c == '?') expression.Append("[^/]");
                else if (c == '{' && pattern.IndexOf('}', i + 1) is var end && end >= 0)
                {
                    expression.Append('(').Append(string.Join("|", pattern[(i + 1)..end].Split(',').Select(part => Regex.Escape(part.Trim())))).Append(')');
                    i = end;
                }
                else if (c == '[' && pattern.IndexOf(']', i + 1) is var last && last > i + 1)
                {
                    expression.Append('[').Append(pattern[i + 1] == '!' ? '^' : pattern[i + 1]).Append(pattern[(i + 2)..last]).Append(']');
                    i = last;
                }
                else expression.Append(Regex.Escape(c.ToString()));
            }
            var ignoreCase = OperatingSystem.IsWindows() || OperatingSystem.IsMacOS() ? RegexOptions.IgnoreCase : RegexOptions.None;
            return new Regex(expression.Append('$').ToString(), ignoreCase | RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1));
        }
    }
}
