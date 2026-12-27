using AegiNext.Desktop.Workspace;
using Avalonia.Controls;

namespace AegiNext.Desktop.EffectDesigner;

internal sealed partial class EffectDesignerWindow
{
    private readonly EffectDesignerPreview preview = new();

    partial void InitializePreview(WorkbenchSession? session)
    {
        preview.Initialize(session, context);
        Part<ContentControl>("LivePreview").Content = preview;
    }

    partial void RenderSource(string source) => preview.UpdateSource(source);

    partial void ClosePreview()
    {
        preview.Dispose();
        DisposalCompletion = preview.DisposalCompletion;
    }
}
