using AegiNext.Desktop.Controls.Common;
using AegiNext.Desktop.I18n;
using AegiNext.Desktop.Startup;
using AegiNext.Desktop.Workspace;
using Avalonia;
using Avalonia.Controls;

namespace AegiNext.Desktop.EffectDesigner;

internal sealed class EffectDesignerWindow : Window
{
    internal EffectDesignerView Editor { get; }
    internal EffectDesignerSession Session => Editor.Session;
    internal WindowTitleBar TitleBar => Editor.TitleBar;
    internal Task DisposalCompletion => Editor.DisposalCompletion;

    public EffectDesignerWindow(DesktopApplicationContext context, WorkbenchSession? session, string? source = null, string? name = null)
    {
        Width = 1260;
        Height = 830;
        MinWidth = 910;
        MinHeight = 620;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        Classes.Add("business-surface");
        Editor = new(context, session, source, name);
        DataContext = Editor.Session;
        Content = Editor;
        var title = this.Bind(TitleProperty, Localization.Observe("Settings.OPEN_EFFECT_DESIGNER").ToBinding());
        Closed += (_, _) =>
        {
            title.Dispose();
            Editor.Dispose();
        };
    }

    internal Task<bool> FlushAsync() => Editor.FlushAsync();
}
