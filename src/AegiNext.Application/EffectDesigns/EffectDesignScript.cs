using System.Collections.Immutable;
using System.Text;
using AegiNext.Core.Effects;

namespace AegiNext.Application.EffectDesigns;

/// <summary>Converts v3 source to ordered, editable directives and expands designs to standalone v3 source.</summary>
public static class EffectDesignScript
{
    public static ImmutableArray<EffectDesignNode> Import(string source)
    {
        var script = EffectScriptParser.Parse(source);
        var lines = source.TrimStart('\uFEFF').Split('\n');
        var nodes = ImmutableArray.CreateBuilder<EffectDesignNode>();
        var firstStatement = script.Statements.IsEmpty ? lines.Length : script.Statements[0].Line - 1;
        for (var index = 0; index < firstStatement; index++)
        {
            var directive = EffectScriptLanguage.GetDirective(lines[index], index + 1);
            if (directive.Length != 0)
            {
                nodes.Add(new() { Kind = Keyword(directive), Text = directive });
            }
        }
        nodes.AddRange(Read(script.Statements));
        return nodes.ToImmutable();

        ImmutableArray<EffectDesignNode> Read(ImmutableArray<EffectScriptStatement> statements)
        {
            var children = ImmutableArray.CreateBuilder<EffectDesignNode>(statements.Length);
            foreach (var statement in statements)
            {
                // Never import the default-context projection. It has already discarded untaken alternatives.
                ImmutableArray<EffectDesignNode> alternatives = [];
                var hasElse = false;
                for (var index = statement.Alternatives.Length - 1; index >= 0; index--)
                {
                    var branch = statement.Alternatives[index];
                    if (branch.Expressions.IsEmpty)
                    {
                        alternatives = Read(branch.Statements);
                        hasElse = true;
                    }
                    else
                    {
                        alternatives = [Create(branch, alternatives, hasElse)];
                        hasElse = false;
                    }
                }
                children.Add(Create(statement, alternatives, hasElse));
            }
            return children.MoveToImmutable();
        }

        EffectDesignNode Create(EffectScriptStatement statement, ImmutableArray<EffectDesignNode> alternatives, bool hasElse)
        {
            var directive = EffectScriptLanguage.GetDirective(lines[statement.Line - 1], statement.Line);
            return new()
            {
                Kind = Keyword(directive),
                Text = directive,
                Children = Read(statement.Statements),
                Alternative = alternatives,
                HasElse = hasElse
            };
        }
    }

    public static ImmutableArray<EffectScriptFormulaSlot> GetExpressions(string line) => EffectScriptFormula.GetSlots(line);

    public static string Export(ImmutableArray<EffectDesignNode> nodes) => Export(nodes, out _);

    public static string Export(ImmutableArray<EffectDesignNode> nodes, out ImmutableDictionary<int, Guid> lineMap)
    {
        var source = Write(nodes, out lineMap, out var error);
        if (error is not null)
        {
            throw error;
        }
        _ = EffectScriptParser.Parse(source);
        return source;
    }

    public static string ExportUnchecked(ImmutableArray<EffectDesignNode> nodes) => ExportUnchecked(nodes, out _);

    /// <summary>Serializes a draft for diagnostics. Only validated exports should be published or executed.</summary>
    public static string ExportUnchecked(ImmutableArray<EffectDesignNode> nodes, out ImmutableDictionary<int, Guid> lineMap)
    {
        return Write(nodes, out lineMap, out _);
    }

    private static string Write(ImmutableArray<EffectDesignNode> nodes, out ImmutableDictionary<int, Guid> lineMap,
        out EffectScriptException? error)
    {
        var lines = new List<(string Text, int Depth)>();
        var map = ImmutableDictionary.CreateBuilder<int, Guid>();
        var pending = new Stack<(EffectDesignNode Node, int Depth, string? Marker)>();
        var size = 0L;
        error = null;
        Push(nodes, 0);
        while (pending.TryPop(out var entry))
        {
            var (node, depth, marker) = entry;
            if (marker is not null)
            {
                Emit(node.Id, marker, depth);
                continue;
            }

            var branch = node.Kind is "if" or "elif";
            var container = branch || node.Kind is "for" or "scope" or "segment";
            var group = node.Kind == "group";
            if ((!branch && (node.HasElse || !node.Alternative.IsEmpty)) || (!container && !group && !node.Children.IsEmpty))
            {
                error ??= new("This directive cannot contain the attached statements.", lines.Count + 1);
            }
            if (group)
            {
                if (node.Children.IsEmpty)
                {
                    error ??= new("An empty action has no implementation.", lines.Count + 1);
                    Emit(node.Id, "", depth);
                }
                Push(node.Children, depth);
                continue;
            }

            var text = node.Text.Trim();
            if (text.Contains('\n') || text.Length == 0 || Keyword(text) != node.Kind || node.Kind is "else" or "end")
            {
                error ??= new("Expected one matching directive per block.", lines.Count + 1);
            }
            Emit(node.Id, text.Replace('\n', ' '), depth);
            if (container && node.Kind != "elif")
            {
                pending.Push((node, depth, "end"));
            }
            if (branch && (node.HasElse || !node.Alternative.IsEmpty))
            {
                if (node.Alternative is [{ Kind: "elif" }])
                {
                    pending.Push((node.Alternative[0], depth, null));
                }
                else
                {
                    Push(node.Alternative, depth + 1);
                    pending.Push((node, depth, "else"));
                }
            }
            Push(node.Children, depth + 1);
        }

        // A valid unindented source may use the entire v3 character budget.
        var indent = size <= EffectScriptParser.MAXIMUM_SOURCE_CHARACTERS;
        var output = new StringBuilder();
        for (var index = 0; index < lines.Count; index++)
        {
            var (text, depth) = lines[index];
            if (index != 0)
            {
                output.Append('\n');
            }
            if (indent)
            {
                output.Append(' ', depth * 4);
            }
            output.Append(text);
        }
        lineMap = map.ToImmutable();
        return output.ToString();

        void Push(ImmutableArray<EffectDesignNode> items, int depth)
        {
            for (var index = items.Length - 1; index >= 0; index--)
            {
                pending.Push((items[index], depth, null));
            }
        }

        void Emit(Guid id, string text, int depth)
        {
            size += text.Length + 4L * depth + (lines.Count == 0 ? 0 : 1);
            lines.Add((text, depth));
            map.Add(lines.Count, id);
        }
    }

    private static string Keyword(string text)
    {
        var length = 0;
        while (length < text.Length && !char.IsWhiteSpace(text[length]))
        {
            length++;
        }
        return text[..length];
    }
}
