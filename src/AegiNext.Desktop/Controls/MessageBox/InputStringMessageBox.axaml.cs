using Avalonia.Controls;
using Avalonia.Controls.Presenters;
using Avalonia.Controls.Primitives;
using Avalonia.Markup.Xaml;

namespace AegiNext.Desktop.Controls.MessageBox;

/// <summary>Present a window showing a draft of single-line, multi-line, or code text.</summary>
public sealed partial class InputStringMessageBox : MessageBoxWindow
{
    private readonly TextBox input;
    private readonly ScriptLineNumberMargin lineNumbers;

    /// <summary>Construct the XAML preview window.</summary>
    public InputStringMessageBox()
    {
        AvaloniaXamlLoader.Load(this);
        input = this.FindControl<TextBox>("MessageBoxStringInput")!;
        lineNumbers = this.FindControl<ScriptLineNumberMargin>("MessageBoxCodeLineNumbers")!;
    }

    /// <summary>Fill in the text using the parameters and set the editing mode accordingly.</summary>
    public InputStringMessageBox(InputStringMessageBoxArgs args) : this()
    {
        if (args.UseCodeEditor)
        {
            input.TemplateApplied += OnEditorTemplateApplied;
        }
        Configure(args, new InputStringMessageBoxViewModel(args));
    }

    protected override bool FocusInput()
    {
        var focused = input.Focus();
        if (DataContext is InputStringMessageBoxViewModel { SelectInitialValue: true })
        {
            input.SelectAll();
        }

        return focused;
    }

    /// <inheritdoc />
    protected override void OnClosed(EventArgs e)
    {
        input.TemplateApplied -= OnEditorTemplateApplied;
        lineNumbers.Connect(null, null);
        base.OnClosed(e);
    }

    private void OnEditorTemplateApplied(object? sender, TemplateAppliedEventArgs e)
    {
        lineNumbers.Connect(e.NameScope.Find<TextPresenter>("PART_TextPresenter"),
            e.NameScope.Find<ScrollViewer>("PART_ScrollViewer"));
    }
}
