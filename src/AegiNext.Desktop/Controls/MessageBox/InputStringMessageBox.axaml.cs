using Avalonia.Controls;
using Avalonia.Controls.Presenters;
using Avalonia.Controls.Primitives;
using Avalonia.Markup.Xaml;

namespace AegiNext.Desktop.Controls.MessageBox;

/// <summary>呈现单行、多行或代码文本草稿窗口。</summary>
public sealed partial class InputStringMessageBox : MessageBoxWindow
{
    private readonly TextBox input;
    private readonly ScriptLineNumberMargin lineNumbers;

    /// <summary>构造 XAML 预览窗口。</summary>
    public InputStringMessageBox()
    {
        AvaloniaXamlLoader.Load(this);
        input = this.FindControl<TextBox>("MessageBoxStringInput")!;
        lineNumbers = this.FindControl<ScriptLineNumberMargin>("MessageBoxCodeLineNumbers")!;
    }

    /// <summary>根据参数预填文字并设置编辑方式。</summary>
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
