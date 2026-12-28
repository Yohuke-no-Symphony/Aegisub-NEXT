using AegiNext.Desktop.Workspace;
using Avalonia.Controls;

namespace AegiNext.Desktop.EffectDesigner;

internal sealed partial class EffectDesignerView
{
    private EffectDesignerPreview? preview;

    partial void InitializePreview(WorkbenchSession? session)
    {
        preview = new EffectDesignerPreview();
        if (Embedded)
        {
            preview.Padding = new Avalonia.Thickness(6);
        }
        preview.Initialize(session, context);
        preview.Inputs.ParameterValuesChanged += OnPreviewParameterValuesChanged;
        if (scriptEditor != null)
        {
            var inputs = preview.Inputs;
            inputs.SampleText = scriptEditor.PreviewText;
            inputs.Duration.RawText = scriptEditor.PreviewDuration.RawText;
            inputs.Style = inputs.Styles.FirstOrDefault(style => style.Id == scriptEditor.SelectedPreviewStyle?.Id) ?? inputs.Styles[0];
            preview.Loop = scriptEditor.PreviewLoop;
        }
        Part<ContentControl>("LivePreview").Content = preview;
    }

    partial void RenderSource(string source) => preview?.UpdateSource(source);

    partial void ClosePreview()
    {
        if (preview is null)
        {
            return;
        }
        if (scriptEditor != null)
        {
            var inputs = preview.Inputs;
            scriptEditor.PreviewText = inputs.SampleText;
            scriptEditor.PreviewDuration.RawText = inputs.Duration.RawText;
            scriptEditor.SelectedPreviewStyle = scriptEditor.PreviewStyles.FirstOrDefault(style => style.Id == inputs.Style?.Id)
                ?? scriptEditor.PreviewStyles.FirstOrDefault();
            scriptEditor.PreviewLoop = preview.Loop;
        }
        preview.Inputs.ParameterValuesChanged -= OnPreviewParameterValuesChanged;
        preview.Dispose();
        DisposalCompletion = DisposalCompletion.IsCompletedSuccessfully
            ? preview.DisposalCompletion
            : Task.WhenAll(DisposalCompletion, preview.DisposalCompletion);
        Part<ContentControl>("LivePreview").Content = null;
        preview = null;
    }
}
