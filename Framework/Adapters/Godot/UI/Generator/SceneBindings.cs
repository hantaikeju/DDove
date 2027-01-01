using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Text;

namespace DDove.UI.Generator;

[Generator]
public sealed class SceneBindings : IIncrementalGenerator
{
    private sealed record Child(string Path, string Type);
    private sealed record Scene(string File, string Script, List<Child> Children);
    private static readonly DiagnosticDescriptor Conflict = new(
        "DDUI001", "Cannot generate UI bindings", "{0}", "DDove.UI",
        DiagnosticSeverity.Warning, isEnabledByDefault: true);

    public void Initialize(IncrementalGeneratorInitializationContext context)
    {
        var scenes = context.AdditionalTextsProvider
            .Where(file => file.Path.EndsWith(".tscn", StringComparison.OrdinalIgnoreCase))
            .Select((file, token) => Parse(file, token))
            .Where(scene => scene != null)
            .Select((scene, _) => scene!);
        var root = context.AnalyzerConfigOptionsProvider.Select((options, _) =>
            options.GlobalOptions.TryGetValue("build_property.ProjectDir", out var dir) ? dir : "");
        context.RegisterSourceOutput(context.CompilationProvider.Combine(root).Combine(scenes.Collect()),
            (output, data) => Generate(output, data.Left.Left, data.Left.Right, data.Right));
    }

    // Read the serialized hierarchy only. No engine startup, script execution or scene mutation.
    private static readonly Regex Attribute = new("""(\w+)="((?:\\.|[^"\\])*)["]""");
    private static readonly Regex Script = new("""^script\s*=\s*ExtResource\(\s*"([^"]+)"\s*\)""");

    private static readonly Regex UniqueName = new(@"^unique_name_in_owner\s*=\s*true\s*(?:;.*)?$");

    private static Scene? Parse(AdditionalText file, CancellationToken token)
    {
        var source = file.GetText(token);
        if (source == null) return null;
        var scripts = new Dictionary<string, string>();
        bool root = false;
        Child? pending = null;
        Scene? scene = null;
        foreach (var span in source.Lines)
        {
            token.ThrowIfCancellationRequested();
            var line = span.ToString().TrimStart();
            // The marker belongs only to the current node, never to its descendants.
            if (line.StartsWith('[')) pending = null;
            bool resource = line.StartsWith("[ext_resource ", StringComparison.Ordinal);
            if (resource || line.StartsWith("[node ", StringComparison.Ordinal))
            {
                var fields = new Dictionary<string, string>();
                foreach (Match match in Attribute.Matches(line))
                    fields[match.Groups[1].Value] = match.Groups[2].Value;
                fields.TryGetValue("type", out var type);
                if (resource)
                {
                    if (type == "Script" && fields.TryGetValue("id", out var id) &&
                        fields.TryGetValue("path", out var path) && path.StartsWith("res://") && path.EndsWith(".cs"))
                        scripts[id] = path[6..];
                    continue;
                }

                root = !fields.TryGetValue("parent", out var parent);
                if (root) continue;
                if (scene == null) return null;
                if (type != null && fields.TryGetValue("name", out var name))
                    pending = new(parent == "." ? name : parent + "/" + name, type);
            }
            else if (pending != null && scene != null && UniqueName.IsMatch(line))
            {
                scene.Children.Add(pending);
                pending = null;
            }
            else if (root && Script.Match(line) is { Success: true } match &&
                     scripts.TryGetValue(match.Groups[1].Value, out var script))
                scene = new(file.Path, script, new());
            else if (line.StartsWith('[')) root = false;
        }
        return scene;
    }

    private static bool DerivesFrom(INamedTypeSymbol? type, INamedTypeSymbol expected)
    {
        for (; type != null; type = type.BaseType)
            if (SymbolEqualityComparer.Default.Equals(type, expected)) return true;
        return false;
    }

    private static void Generate(SourceProductionContext output, Compilation compilation, string dir,
                                 ImmutableArray<Scene> scenes)
    {
        if (dir.Length == 0 || scenes.IsEmpty ||
            compilation.GetTypeByMetadataName("Godot.Control") is not { } control) return;

        var scripts = compilation.SyntaxTrees.Where(t => !string.IsNullOrEmpty(t.FilePath))
            .ToLookup(t => Path.GetRelativePath(dir, t.FilePath).Replace('\\', '/'), StringComparer.Ordinal);
        foreach (var group in scenes.GroupBy(s => s.Script, StringComparer.Ordinal))
        {
            var tree = scripts[group.Key].FirstOrDefault();
            if (tree == null) continue;
            string name = Path.GetFileNameWithoutExtension(group.Key);
            var declaration = tree.GetRoot(output.CancellationToken).DescendantNodes()
                .OfType<ClassDeclarationSyntax>().FirstOrDefault(c => c.Identifier.ValueText == name &&
                    c.TypeParameterList == null && c.Modifiers.Any(SyntaxKind.PartialKeyword));
            if (declaration == null || compilation.GetSemanticModel(tree).GetDeclaredSymbol(declaration)
                is not INamedTypeSymbol { ContainingType: null } owner) continue;

            var children = group.SelectMany(s => s.Children).Where(n =>
                DerivesFrom(compilation.GetTypeByMetadataName("Godot." + n.Type), control))
                .OrderBy(n => n.Path, StringComparer.Ordinal).ToList();
            if (children.Count == 0) continue;
            if (group.Count() > 1)
            {
                output.ReportDiagnostic(Diagnostic.Create(Conflict, declaration.Identifier.GetLocation(),
                    $"Multiple scenes use {group.Key}. Use a distinct root script for each UI layout: " +
                    string.Join(", ", group.Select(s => Path.GetFileName(s.File)))));
                continue;
            }
            if (name == "UI" || owner.GetMembers("UI").Length != 0)
            {
                output.ReportDiagnostic(Diagnostic.Create(Conflict, declaration.Identifier.GetLocation(),
                    $"Name conflict with UI in {name}. Automatic bindings skipped."));
                continue;
            }
            var ns = owner.ContainingNamespace.IsGlobalNamespace ? "" : owner.ContainingNamespace.ToDisplayString();
            output.AddSource($"{ns}.{name}.UI.g.cs".TrimStart('.'),
                SourceText.From(Render(ns, name, children), Encoding.UTF8));
        }
    }

    private static string Identifier(string text)
    {
        var value = new StringBuilder();
        foreach (char c in text)
            value.Append(char.IsLetterOrDigit(c) || c == '_' ? c : '_');
        if (value.Length == 0 || char.IsDigit(value[0])) value.Insert(0, '_');
        return value.ToString();
    }

    private static string Render(string ns, string name, List<Child> children)
    {
        var code = new StringBuilder("// <auto-generated/>\n#nullable enable\n");
        if (ns.Length > 0) code.AppendLine($"namespace {ns};");
        code.AppendLine($"partial class @{name}").AppendLine("{")
            .AppendLine("    private __DDoveControls? __ddoveControls;")
            .AppendLine("    private __DDoveControls UI => __ddoveControls ??= new(this);")
            .AppendLine("    private sealed class __DDoveControls(global::Godot.Node root)")
            .AppendLine("    {");
        var used = new HashSet<string>(StringComparer.Ordinal) { "__DDoveControls", "root",
            "Equals", "GetHashCode", "GetType", "ToString", "ReferenceEquals", "MemberwiseClone", "Finalize" };
        var counts = children.GroupBy(n => Identifier(Path.GetFileName(n.Path)))
                             .ToDictionary(g => g.Key, g => g.Count());
        foreach (var node in children)
        {
            string leaf = Identifier(Path.GetFileName(node.Path));
            string candidate = counts[leaf] == 1 ? leaf : Identifier(node.Path);
            string member = candidate;
            for (int i = 2; !used.Add(member); i++) member = candidate + "_" + i;
            string path = SymbolDisplay.FormatLiteral(node.Path, quote: true);
            string type = "global::Godot." + node.Type;
            code.AppendLine($"        public {type} @{member} => field ??= root.GetNode<{type}>({path});");
        }
        return code.AppendLine("    }").AppendLine("}").ToString();
    }
}
