using System.Collections.Immutable;
using AegiNext.Application.Presets;
using AegiNext.Application.Speakers;
using AegiNext.Core.Effects;
using AegiNext.Core.Presets;
using AegiNext.Desktop.EffectLibrary.Effects;
using AegiNext.Desktop.I18n;
using AegiNext.Export.Presets;
using AegiNext.Desktop.Settings.Speakers;
using CommunityToolkit.Mvvm.ComponentModel;

namespace AegiNext.Desktop.EffectLibrary.Transfer;

/// <summary>Export the materials or visible results of the tree structure; the selection status of each group is derived from the current item.</summary>
internal sealed class EffectLibraryExportNode : ObservableObject
{
    private readonly string? titleKey;
    private readonly EffectScriptTemplate? builtin;
    private readonly ImmutableArray<EffectLibraryExportNode> allChildren = [];
    private IReadOnlyList<EffectLibraryExportNode> children = [];
    private bool selected;
    private bool enabled = true;
    private bool matchesSearch = true;
    private bool expanded;
    private int visibleCount;
    private int visibleSelected;

    internal EffectLibraryExportNode(string titleKey, ImmutableArray<EffectLibraryExportNode> children)
    {
        this.titleKey = titleKey;
        allChildren = children;
        this.children = children;
        expanded = true;
    }

    internal EffectLibraryExportNode(SubtitleStylePreset style)
    {
        Style = style;
    }

    internal EffectLibraryExportNode(EffectScriptPreset effect)
    {
        Effect = effect;
        DslId = EffectScriptParser.Parse(effect.Source).Id;
    }

    internal EffectLibraryExportNode(EffectScriptTemplate template)
    {
        builtin = template;
        DslId = template.Script.Id;
        Effect = EffectScriptLibraryItem.FromBuiltin(template).Preset;
    }

    internal EffectLibraryExportNode(SpeakerVoiceProfile voice)
    {
        Voice = voice;
        var groups = ImmutableArray.CreateBuilder<EffectLibraryExportNode>();
        if (!voice.Samples.IsEmpty)
        {
            groups.Add(new("EffectLibrary.VoiceSamplesTab", [.. voice.Samples.Select(item => new EffectLibraryExportNode(voice, item, null))]));
        }
        if (!voice.Models.IsEmpty)
        {
            groups.Add(new("EffectLibrary.VoiceModelsTab", [.. voice.Models.OrderByDescending(item => item.CreatedAtUtc)
                .Select(item => new EffectLibraryExportNode(voice, null, item))]));
        }
        allChildren = groups.ToImmutable();
        children = allChildren;
        expanded = true;
    }

    private EffectLibraryExportNode(SpeakerVoiceProfile voice, SpeakerVoiceClip? clip, SpeakerVoiceModel? model)
    {
        Voice = voice;
        Clip = clip;
        Model = model;
    }

    internal SpeakerVoiceClip? Clip { get; }
    internal SpeakerVoiceModel? Model { get; }
    internal IEnumerable<EffectLibraryExportNode> Subtree => allChildren.SelectMany(child => child.Subtree).Prepend(this);
    internal IEnumerable<EffectLibraryExportNode> Leaves => Subtree.Where(node => !node.IsGroup);

    internal static SpeakerVoiceProfile SelectedVoice(IGrouping<Guid, EffectLibraryExportNode> selection)
    {
        var voice = selection.First().Voice!;
        var hashes = selection.Select(node => node.Clip?.Sha256).OfType<string>().ToHashSet(StringComparer.Ordinal);
        var ids = selection.Select(node => node.Model?.Id).OfType<Guid>().ToHashSet();
        return voice with
        {
            Samples = [.. voice.Samples.Where(clip => hashes.Contains(clip.Sha256))],
            Models = [.. voice.Models.Where(model => ids.Contains(model.Id))],
            ActiveModelId = null,
            LastModelVersion = 0,
            IsPartial = hashes.Count != voice.Samples.Length || ids.Count != voice.Models.Length
        };
    }

    internal EffectLibraryExportNode(VideoExportPreset exportPreset) => ExportPreset = exportPreset;

    internal event Action<EffectLibraryExportNode, bool>? SelectionRequested;
    internal ImmutableArray<EffectLibraryExportNode> AllChildren => allChildren;
    public SubtitleStylePreset? Style { get; }
    public EffectScriptPreset? Effect { get; private set; }
    public SpeakerVoiceProfile? Voice { get; }
    public VideoExportPreset? ExportPreset { get; }
    public string? DslId { get; }
    public bool IsGroup => titleKey is not null || !allChildren.IsEmpty;
    public string Name => titleKey is not null ? Localization.Get(titleKey) :
        Clip is { } clip ? clip.Origin?.FileName ?? clip.Sha256[..12] :
        Model is { } model ? $"v{model.Version} · {SpeakerModelCatalog.Packages.FirstOrDefault(package => package.Id == model.Compatibility.ModelId)?.Name ?? model.Compatibility.ModelId}" :
        Style?.Name ?? Effect?.Name ?? Voice?.Speaker.Name ?? ExportPreset!.Name;
    public IReadOnlyList<EffectLibraryExportNode> Children => children;
    public bool MatchesSearch => matchesSearch;
    public bool CanSelect => enabled && (!IsGroup || Children.Count > 0);
    public bool HasDetails => IsGroup || DslId is not null || Voice is not null;
    public string Details => IsGroup
        ? Localization.Format("EffectLibrary.ExportVisibleGroupSummary", visibleSelected, visibleCount)
        : Clip is { } clip ? Localization.Format("EffectLibrary.VoiceSampleDuration", (double)clip.Duration.Numerator / clip.Duration.Denominator)
        : Model is { } model ? Localization.Format("EffectLibrary.VoiceSampleCount", model.SampleCount)
        : Voice is { } voice ? Localization.Format("EffectLibrary.VoiceSampleCount", voice.Samples.Length)
        : DslId is not null ? Localization.Format("EffectLibrary.ExportDslId", DslId) : string.Empty;

    public bool IsExpanded
    {
        get => expanded;
        set => SetProperty(ref expanded, value);
    }

    public bool? IsChecked
    {
        get
        {
            if (!IsGroup)
            {
                return selected;
            }
            return visibleSelected == 0 ? false : visibleSelected == visibleCount ? true : null;
        }
        set
        {
            if (!CanSelect || value is null)
            {
                return;
            }
            var next = IsGroup && IsChecked is null || value.Value;
            if (!IsGroup && selected == next)
            {
                return;
            }
            SelectionRequested?.Invoke(this, next);
        }
    }

    internal void SetSelected(bool value)
    {
        if (selected != value)
        {
            selected = value;
            OnPropertyChanged(nameof(IsChecked));
        }
    }

    internal void SetEnabled(bool value)
    {
        if (enabled != value)
        {
            enabled = value;
            OnPropertyChanged(nameof(CanSelect));
        }
    }

    internal void ApplySearch(string query, bool root = true)
    {
        var matches = query.Length == 0 || !root && (Name.Contains(query, StringComparison.OrdinalIgnoreCase) ||
            DslId?.Contains(query, StringComparison.OrdinalIgnoreCase) == true);
        foreach (var child in allChildren)
        {
            child.ApplySearch(matches ? string.Empty : query, false);
        }
        if (IsGroup)
        {
            children = allChildren.Where(child => child.matchesSearch).ToArray();
            OnPropertyChanged(nameof(Children));
            OnPropertyChanged(nameof(CanSelect));
        }
        matchesSearch = matches || children.Count > 0;
        OnPropertyChanged(nameof(MatchesSearch));
        NotifySelection();
    }

    internal void NotifySelection()
    {
        if (IsGroup)
        {
            visibleCount = Children.Sum(child => child.IsGroup ? child.visibleCount : 1);
            visibleSelected = Children.Sum(child => child.IsGroup ? child.visibleSelected : child.selected ? 1 : 0);
        }
        OnPropertyChanged(nameof(IsChecked));
        OnPropertyChanged(nameof(Details));
    }

    internal void RefreshLanguage()
    {
        if (builtin is not null)
        {
            Effect = EffectScriptLibraryItem.FromBuiltin(builtin).Preset;
        }
        OnPropertyChanged(nameof(Name));
        OnPropertyChanged(nameof(Details));
    }
}
