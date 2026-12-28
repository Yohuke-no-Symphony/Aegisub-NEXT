using System.Collections.Immutable;
using System.Globalization;
using AegiNext.Application.EffectDesigns;
using AegiNext.Core.Effects;
using AegiNext.Desktop.I18n;

namespace AegiNext.Desktop.EffectDesigner;

/// <summary>Edits one slot against the current directive, including changes made in adjacent fields.</summary>
internal sealed class InspectorExpression(EffectDesignerSession session, EffectDesignNode node,
    ImmutableArray<EffectScriptFormulaSlot> slots, int index, Action<EffectDesignNode> changed)
{
    private EffectDesignDocument Work => session.Document;
    private string Field => $"formula-{node.Id}-{Key}";
    internal string Key { get; } = index.ToString(CultureInfo.InvariantCulture);
    internal EffectScriptFormulaSlot Slot => slots[index];
    internal bool IsPercentage => InspectorValue.IsPercentage(node, Slot);

    private readonly EffectScriptParameterKind? expected = InspectorValue.ExpectedKind(node, slots, index);
    private readonly bool rotation = slots[index].Role == "value" && slots.Count(s => s.Role == "value") == 1 &&
        FormulaKeyframe.Read(node.Text, slots)?.Property == "rotation";

    internal bool Accepts(EffectScriptParameterKind kind) =>
        kind == expected || rotation && kind is EffectScriptParameterKind.NUMBER or EffectScriptParameterKind.VECTOR3;

    // Preserve the existing formula draft format. Direct input drafts carry their component
    // so an incomplete percentage is restored in display units, never interpreted as DSL.
    private string Prefix(int? component) => component == null ? Key + "\n" :
        string.Create(CultureInfo.InvariantCulture, $"{Key}:{component}\n");

    internal string? Draft(int? component = null)
    {
        var raw = Work.Drafts.GetValueOrDefault(node.Id);
        var prefix = Prefix(component);
        return raw?.StartsWith(prefix, StringComparison.Ordinal) == true ? raw[prefix.Length..] : null;
    }

    internal void SaveDraft(string? text, int? component = null)
    {
        var drafts = text == null ? Work.Drafts.Remove(node.Id) : Work.Drafts.SetItem(node.Id, Prefix(component) + text);
        session.Edit(Work with { Drafts = drafts }, Field);
    }

    private EffectDesignNode Replace(string formula, int component = -1)
    {
        var active = Work.Nodes.Walk().First(n => n.Id == node.Id);
        var live = EffectDesignScript.GetExpressions(active.Text);
        if (index >= live.Length || live[index].Role != Slot.Role)
        {
            throw new EffectScriptException(Localization.Get("EffectDesigner.DraftIssue"));
        }
        var target = live[index];
        if (component >= 0)
        {
            var parts = BlockFields.Components(target);
            if (component >= parts.Length || parts.Length == 1)
            {
                throw new EffectScriptException(Localization.Get("EffectDesigner.DraftIssue"));
            }
            target = parts[component];
        }
        return active with { Text = target.Replace(active.Text, formula) };
    }

    internal static string? ValidateDirective(EffectDesignDocument work, EffectDesignNode candidate)
    {
        // An unrelated invalid statement should not prevent repairing this line.
        var map = ImmutableDictionary<int, Guid>.Empty;
        try
        {
            EffectDesignScript.Export(work.Nodes.Update(candidate.Id, _ => candidate), out map);
            return null;
        }
        catch (EffectScriptException error)
        {
            return !map.TryGetValue(error.Line, out var id) || id == candidate.Id ? error.Message : null;
        }
        catch (Exception error) when (error is ArgumentException or FormatException or InvalidOperationException or OverflowException)
        {
            return error.Message;
        }
    }

    internal string? Validate(string formula) => ValidateDirective(Work, Replace(formula));

    internal string? Apply(string source, int component = -1)
    {
        try
        {
            var candidate = Replace(source, component);
            var issue = ValidateDirective(Work, candidate);
            if (issue == null)
            {
                Commit(candidate);
            }
            return issue;
        }
        catch (EffectScriptException error)
        {
            return error.Message;
        }
    }

    internal void Commit(string formula) => Commit(Replace(formula));

    private void Commit(EffectDesignNode candidate)
    {
        if (session.Selected is { Kind: "group" } group && Slot.Role == "value" &&
            FormulaKeyframe.HoldPercent(group) > 0 && (group.Children[1].Id == node.Id || group.Children[2].Id == node.Id))
        {
            // The two ends of a generated plateau share a value until edited on the child canvas.
            var other = group.Children[group.Children[1].Id == node.Id ? 2 : 1];
            var mirror = FormulaKeyframe.Read(other.Text)! with { Value = FormulaKeyframe.Read(candidate.Text)!.Value };
            session.Edit(Work with
            {
                Nodes = Work.Nodes.Update(node.Id, _ => candidate).Update(other.Id, n => n with { Text = mirror.Text }),
                Drafts = Work.Drafts.Remove(node.Id)
            }, Field);
        }
        else
        {
            session.ChangeNode(candidate, Field);
        }
        changed(candidate);
    }
}
