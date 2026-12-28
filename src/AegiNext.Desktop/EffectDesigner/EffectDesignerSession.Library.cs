using AegiNext.Application.EffectDesigns;
using AegiNext.Application.Presets;
using AegiNext.Desktop.Editing;

namespace AegiNext.Desktop.EffectDesigner;

internal sealed partial class EffectDesignerSession
{
    internal bool Saving => saving;
    internal EffectScriptPreset? SavedPreset { get; private set; }

    internal EffectDesignDocument AsPersonalCopy(EffectDesignDocument document)
    {
        var names = context.EffectLibrary.Snapshot.Effects.Presets.Select(item => item.Name);
        return document with { Name = LibraryEntryName.Suggest(document.Name, names) };
    }

    internal static EffectDesignDocument FromPreset(EffectScriptPreset preset) =>
        NewWork(preset.Source, preset.Name) with { WorkId = preset.Id };

    private async Task SaveScriptAsync()
    {
        var document = Document;
        var previous = SavedPreset;
        var source = ValidSource ?? EffectDesignScript.Export(document.Nodes);
        if (previous != null)
        {
            source = EffectDesignScript.PreserveFormatting(previous.Source, source);
        }
        var next = new EffectScriptPreset(document.WorkId, document.Name.Trim(), source);
        if (previous == next)
        {
            return;
        }
        await context.Initialization;
        await context.SaveEffectScriptAsync(next, previous);
        SavedPreset = next;
    }
}
