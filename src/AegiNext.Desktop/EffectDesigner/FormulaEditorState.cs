using System.Collections.Immutable;
using AegiNext.Core.Effects;

namespace AegiNext.Desktop.EffectDesigner;

/// <summary>Maintains a single expression across text, nested blocks and recoverable incomplete input.</summary>
internal sealed class FormulaEditorState
{
    private readonly Func<string, string?>? validate;
    private readonly Action<string> commit;
    private readonly Action<string?>? draftChanged;
    private string accepted;

    public FormulaEditorState(string expression, Action<string> commit, Func<string, string?>? validate,
        Action<string?>? draftChanged, string? initialDraft)
    {
        this.validate = validate;
        this.commit = commit;
        this.draftChanged = draftChanged;
        accepted = expression;
        Text = initialDraft ?? expression;
        Parse(Text);
    }

    public string Text { get; private set; }
    public string? Error { get; private set; }
    public EffectScriptExpression? Root { get; private set; }
    public bool CanShowBlocks { get; private set; }

    public void Edit(string text)
    {
        if (Text == text)
        {
            return;
        }
        Text = text;
        Parse(text);
        Publish();
    }

    public void Restore()
    {
        Text = accepted;
        Parse(Text);
        draftChanged?.Invoke(null);
    }

    public EffectScriptExpression Get(ImmutableArray<int> path)
    {
        var current = Root ?? throw new InvalidOperationException();
        foreach (var index in path)
        {
            current = current.Arguments[index];
        }
        return current;
    }

    public void Replace(ImmutableArray<int> path, string expression)
    {
        try
        {
            var replacement = EffectScriptFormula.Parse(expression);
            Edit(EffectScriptFormula.Format(ReplaceNode(path, replacement)));
        }
        catch (EffectScriptException error)
        {
            // Keep the invalid token in the draft without corrupting the last parsed tree or preview.
            var token = new EffectScriptExpression(EffectScriptExpressionKind.NAME, expression, [], 1, 1);
            Text = EffectScriptFormula.Format(ReplaceNode(path, token));
            CanShowBlocks = false;
            Error = error.Message;
            draftChanged?.Invoke(Text);
        }
    }

    public void ChangeOperator(ImmutableArray<int> path, string operation)
    {
        var next = Get(path) with { Text = operation };
        Edit(EffectScriptFormula.Format(ReplaceNode(path, next)));
    }

    private EffectScriptExpression ReplaceNode(ImmutableArray<int> path, EffectScriptExpression replacement)
    {
        var ancestors = new List<EffectScriptExpression>(path.Length);
        var current = Root ?? throw new InvalidOperationException();
        foreach (var index in path)
        {
            ancestors.Add(current);
            current = current.Arguments[index];
        }
        for (var index = path.Length - 1; index >= 0; index--)
        {
            var parent = ancestors[index];
            replacement = parent with { Arguments = parent.Arguments.SetItem(path[index], replacement) };
        }
        return replacement;
    }

    private void Parse(string text)
    {
        CanShowBlocks = false;
        try
        {
            Root = EffectScriptFormula.Parse(text);
            CanShowBlocks = true;
            Error = validate?.Invoke(text);
        }
        catch (Exception error) when (error is FormatException or InvalidDataException or ArgumentException or OverflowException)
        {
            Error = error.Message;
        }
    }

    private void Publish()
    {
        if (Error != null)
        {
            draftChanged?.Invoke(Text);
        }
        else if (Text != accepted)
        {
            accepted = Text;
            commit(Text);
        }
        else
        {
            draftChanged?.Invoke(null);
        }
    }
}
