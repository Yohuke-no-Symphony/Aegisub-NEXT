using System.Collections.Immutable;
using AegiNext.Application.EffectDesigns;
using AegiNext.Application.Presets;
using AegiNext.Application.Speakers;
using AegiNext.Core.Effects;
using AegiNext.Core.Presets;
using AegiNext.Desktop.Editing;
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
    private readonly string? sectionOwner;
    private readonly EffectScriptTemplate? builtin;
    private string? sampleContext;
    private readonly ImmutableArray<EffectLibraryExportNode> allChildren = [];
    private IReadOnlyList<EffectLibraryExportNode> children = [];
    private bool selected;
    private bool enabled = true;
    private bool matchesSearch = true;
    private bool expanded;
    private bool? searchExpansion;
    private int visibleCount;
    private int visibleSelected;

    internal EffectLibraryExportNode(string titleKey, ImmutableArray<EffectLibraryExportNode> children, string? sectionOwner = null)
    {
        this.titleKey = titleKey;
        this.sectionOwner = sectionOwner;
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
            groups.Add(new("EffectLibrary.VoiceSamplesTab", CreateSampleNodes(voice), voice.Speaker.Name));
        }
        if (!voice.Models.IsEmpty)
        {
            groups.Add(new("EffectLibrary.VoiceModelsTab", [.. voice.Models.OrderByDescending(item => item.CreatedAtUtc)
                .Select(item => new EffectLibraryExportNode(voice, null, item))], voice.Speaker.Name));
        }
        allChildren = groups.ToImmutable();
        children = allChildren;
    }

    private EffectLibraryExportNode(SpeakerVoiceProfile voice, SpeakerVoiceClip? clip, SpeakerVoiceModel? model)
    {
        Voice = voice;
        Clip = clip;
        Model = model;
        if (clip?.Origin is { Start: { } start, End: { } end })
        {
            var from = TimelineTimeText.Format(start);
            var to = TimelineTimeText.Format(end);
            sampleContext = to.StartsWith("00:", StringComparison.Ordinal)
                ? $"{from[3..]} – {to[3..]}"
                : $"{from} – {to}";
        }
    }

    private static ImmutableArray<EffectLibraryExportNode> CreateSampleNodes(SpeakerVoiceProfile voice)
    {
        var samples = voice.Samples.Select(clip => new EffectLibraryExportNode(voice, clip, null)).ToImmutableArray();
        foreach (var group in samples.GroupBy(node => (node.Clip!.Origin?.FileName, node.sampleContext)))
        {
            if (group.Count() == 1)
            {
                continue;
            }
            var ordinal = 0;
            foreach (var sample in group)
            {
                ordinal++;
                sample.sampleContext = sample.sampleContext is { } range ? $"#{ordinal} · {range}" : $"#{ordinal}";
            }
        }
        return samples;
    }

    private string FormatSampleDetails(SpeakerVoiceClip clip)
    {
        var duration = Localization.Format("EffectLibrary.VoiceSampleDuration", (double)clip.Duration.Numerator / clip.Duration.Denominator);
        return sampleContext is null ? duration : $"{sampleContext} · {duration}";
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

    internal EffectLibraryExportNode(EffectBlock block) => Block = block;

    internal EffectLibraryExportNode(VideoExportPreset exportPreset) => ExportPreset = exportPreset;

    internal event Action<EffectLibraryExportNode, bool>? SelectionRequested;
    internal event Action? ExpansionChanged;
    internal ImmutableArray<EffectLibraryExportNode> AllChildren => allChildren;
    public SubtitleStylePreset? Style { get; }
    public EffectScriptPreset? Effect { get; private set; }
    public SpeakerVoiceProfile? Voice { get; }
    public VideoExportPreset? ExportPreset { get; }
    public EffectBlock? Block { get; }
    public string? DslId { get; }
    public bool IsGroup => titleKey is not null || !allChildren.IsEmpty;
    public bool IsVoiceSection => sectionOwner is not null;
    public string ReviewHeading => IsVoiceSection ? $"{sectionOwner}  /  {Name}" : Name;
    public bool IsVoiceItem => Clip is not null || Model is not null;
    public bool IsCharacter => Voice is not null && !IsVoiceItem;
    public bool IsProfileOnly => IsCharacter && !IsGroup;
    public bool HasExpansionColumn => IsVoiceSection || IsCharacter;
    public bool CanExpand => HasExpansionColumn && IsGroup;
    public string? CharacterColor => IsCharacter ? Voice!.Speaker.Color : null;
    public string CategoryCount => $"{visibleSelected} / {visibleCount}";
    public string CategoryName => titleKey switch
    {
        "EffectLibrary.Voices" => Localization.Get("EffectLibrary.ExportVoicesCategory"),
        "EffectLibrary.ExportPresets" => Localization.Get("EffectLibrary.ExportPresetsCategory"),
        _ => Name
    };
    public string CategoryIcon => titleKey switch
    {
        "EffectLibrary.StyleKind" => "Styles",
        "EffectLibrary.EffectKind" => "ManageEffectScripts",
        "EffectLibrary.BlockKind" => "EffectBlock.group",
        "EffectLibrary.Voices" => "Waveform",
        "EffectLibrary.ExportPresets" => "Export",
        _ => "Settings"
    };
    public string ExpansionAction => Localization.Format(IsExpanded ? "EffectLibrary.ExportCollapse" : "EffectLibrary.ExportExpand", Name);
    internal int VisibleSelected => IsGroup ? visibleSelected : selected ? 1 : 0;
    public string Name => titleKey is not null ? Localization.Get(titleKey) :
        Clip is { } clip ? clip.Origin?.FileName ?? Localization.Get("EffectLibrary.VoiceUnknownSource") :
        Model is { } model ? $"v{model.Version} · {SpeakerModelCatalog.Packages.FirstOrDefault(package => package.Id == model.Compatibility.ModelId)?.Name ?? model.Compatibility.ModelId}" :
        Style?.Name ?? Effect?.Name ?? Block?.Name ?? Voice?.Speaker.Name ?? ExportPreset!.Name;
    public IReadOnlyList<EffectLibraryExportNode> Children => children;
    public bool MatchesSearch => matchesSearch;
    public bool CanSelect => enabled && (!IsGroup || Children.Count > 0);
    public bool HasDetails => IsGroup || DslId is not null || Voice is not null;
    public string Details => IsGroup
        ? Localization.Format("EffectLibrary.ExportVisibleGroupSummary", visibleSelected, visibleCount)
        : Clip is { } clip ? FormatSampleDetails(clip)
        : Model is { } model ? Localization.Format("EffectLibrary.VoiceSampleCount", model.SampleCount)
        : IsProfileOnly ? Localization.Format("EffectLibrary.ExportVisibleGroupSummary", VisibleSelected, 1)
        : DslId is not null ? Localization.Format("EffectLibrary.ExportDslId", DslId) : string.Empty;

    public bool IsExpanded
    {
        get => searchExpansion ?? expanded;
        set
        {
            if (value == IsExpanded)
            {
                return;
            }
            if (searchExpansion.HasValue)
            {
                searchExpansion = value;
            }
            else
            {
                expanded = value;
            }
            OnPropertyChanged();
            OnPropertyChanged(nameof(ExpansionAction));
            ExpansionChanged?.Invoke();
        }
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
            if (IsProfileOnly)
            {
                OnPropertyChanged(nameof(Details));
            }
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

    internal void ApplySearch(string query, bool root = true, bool filtering = false)
    {
        filtering |= query.Length > 0;
        var matches = query.Length == 0 || !root && (Name.Contains(query, StringComparison.OrdinalIgnoreCase) ||
            DslId?.Contains(query, StringComparison.OrdinalIgnoreCase) == true);
        foreach (var child in allChildren)
        {
            child.ApplySearch(matches ? string.Empty : query, false, filtering);
        }
        if (IsGroup)
        {
            children = matches ? allChildren : allChildren.Where(child => child.matchesSearch).ToArray();
            if (CanExpand)
            {
                searchExpansion = filtering ? !matches || expanded : null;
                OnPropertyChanged(nameof(IsExpanded));
                OnPropertyChanged(nameof(ExpansionAction));
            }
            OnPropertyChanged(nameof(Children));
            OnPropertyChanged(nameof(CanSelect));
        }
        matchesSearch = matches || children.Count > 0;
        OnPropertyChanged(nameof(MatchesSearch));
    }

    internal void NotifySelection()
    {
        var count = 0;
        var checkedCount = 0;
        foreach (var child in Children)
        {
            count += child.IsGroup ? child.visibleCount : 1;
            checkedCount += child.VisibleSelected;
        }
        if (count == visibleCount && checkedCount == visibleSelected)
        {
            return;
        }
        visibleCount = count;
        visibleSelected = checkedCount;
        OnPropertyChanged(nameof(CategoryCount));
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
        OnPropertyChanged(nameof(CategoryName));
        OnPropertyChanged(nameof(ReviewHeading));
        OnPropertyChanged(nameof(ExpansionAction));
        OnPropertyChanged(nameof(Details));
    }
}
