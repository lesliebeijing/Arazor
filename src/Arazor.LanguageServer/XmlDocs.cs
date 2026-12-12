using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Threading;
using System.Xml.Linq;
using Arazor.LanguageServer.Projects;
using Microsoft.CodeAnalysis;

namespace Arazor.LanguageServer;

/// <summary>
/// The XML documentation file that ships beside an assembly (Avalonia's and the framework's do), read for what a
/// hover can say about the types in it. Documentation providers are what Roslyn asks for a symbol's documentation.
/// </summary>
internal sealed class XmlDocumentation : DocumentationProvider
{
    private static readonly Dictionary<string, XmlDocumentation?> Known = new(Paths.Comparison);

    private readonly string _path;
    private Dictionary<string, string>? _members;

    private XmlDocumentation(string path) => _path = path;

    /// <summary>The documentation beside an assembly, or null when there is none.</summary>
    public static DocumentationProvider? For(string assemblyPath)
    {
        var path = Path.ChangeExtension(assemblyPath, ".xml");
        lock (Known)
        {
            if (!Known.TryGetValue(path, out var provider))
            {
                provider = File.Exists(path) ? new XmlDocumentation(path) : null;
                Known[path] = provider;
            }
            return provider;
        }
    }

    /// <remarks>The file is read the first time something is asked about it: most assemblies are never hovered.</remarks>
    protected override string GetDocumentationForSymbol(string documentationMemberId, CultureInfo preferredCulture, CancellationToken cancellationToken = default)
    {
        if (_members == null)
        {
            var members = new Dictionary<string, string>(StringComparer.Ordinal);
            try
            {
                foreach (var member in XDocument.Load(_path).Root?.Elements("member") ?? [])
                {
                    var id = (string?)member.Attribute("name");
                    if (id != null) members[id] = member.ToString(SaveOptions.DisableFormatting);
                }
            }
            catch (Exception ex) when (ex is System.Xml.XmlException or IOException or UnauthorizedAccessException)
            {
                // Unreadable documentation is no documentation.
            }
            _members = members;
        }
        return _members.TryGetValue(documentationMemberId, out var xml) ? xml : string.Empty;
    }

    public override bool Equals(object? obj) => obj is XmlDocumentation other && Paths.Comparison.Equals(_path, other._path);

    public override int GetHashCode() => Paths.Comparison.GetHashCode(_path);
}
