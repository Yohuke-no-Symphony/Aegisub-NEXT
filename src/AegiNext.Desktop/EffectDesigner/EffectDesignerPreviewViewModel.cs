using System.Collections.Immutable;
using AegiNext.Core.Effects;
using AegiNext.Core.Presets;
using AegiNext.Core.Timing;
using AegiNext.Desktop.Editing;
using AegiNext.Desktop.I18n;
using AegiNext.Desktop.Rendering;
using CommunityToolkit.Mvvm.ComponentModel;

namespace AegiNext.Desktop.EffectDesigner;

internal sealed class EffectDesignerPreviewViewModel : ObservableObject
{
    private int mode;
    private bool video;
    private bool canUseVideo;
    private bool hasProject;
    private bool? karaoke;
    private bool usesKaraoke;
    private bool playing;
    private bool ready;
    private bool showActionHint;
    private double duration;
    private double position;
    private string text = Localization.Get("EffectDesigner.PreviewSampleText");
    private string? error;
    private EffectScriptParameterDraftSet? parameters;
    private ImmutableArray<SubtitleStylePreset> styles = [];
    private SubtitleStylePreset? style;
    private readonly Guid defaultId = Guid.NewGuid();

    internal EffectDesignerPreviewViewModel()
    {
        Duration.Load(2);
        Duration.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(NumericValueDraft.RawText) && IsSample)
            {
                InputChanged?.Invoke();
            }
        };
    }

    internal event Action? InputChanged;
    internal event Action? ParameterValuesChanged;
    internal ImmutableDictionary<string, EffectScriptParameterValue>? ParameterValues { get; private set; }
    public NumericValueDraft Duration { get; } = new();
    public bool IsSample => Mode == 0;
    public bool CanOpenOptions => IsSample || HasParameters;

    public int Mode
    {
        get => mode;
        set
        {
            if (value is 0 or 1 && SetProperty(ref mode, value))
            {
                OnPropertyChanged(nameof(IsSample));
                OnPropertyChanged(nameof(CanOpenOptions));
                InputChanged?.Invoke();
            }
        }
    }

    public string SampleText
    {
        get => text;
        set
        {
            if (SetProperty(ref text, value))
            {
                InputChanged?.Invoke();
            }
        }
    }

    public bool HasProject
    {
        get => hasProject;
        internal set => SetProperty(ref hasProject, value);
    }

    public bool CanUseVideo
    {
        get => canUseVideo;
        internal set => SetProperty(ref canUseVideo, value);
    }

    public bool UseVideo
    {
        get => video;
        set
        {
            if (SetProperty(ref video, value))
            {
                InputChanged?.Invoke();
            }
        }
    }

    public bool Karaoke
    {
        get => karaoke ?? usesKaraoke;
        set
        {
            if (Karaoke != value)
            {
                karaoke = value;
                OnPropertyChanged();
                InputChanged?.Invoke();
            }
        }
    }

    public EffectScriptParameterDraftSet? Parameters => parameters;
    public bool HasParameters => Parameters?.Rows.Count > 0;
    public ImmutableArray<SubtitleStylePreset> Styles => styles;
    public SubtitleStylePreset? Style
    {
        get => style;
        set
        {
            if (value is not null && SetProperty(ref style, value) && IsSample)
            {
                InputChanged?.Invoke();
            }
        }
    }

    internal void SetStyles(IEnumerable<SubtitleStylePreset> presets)
    {
        var previous = style;
        styles = [new(defaultId, Localization.Get("EffectLibrary.EffectPreviewDefaultStyle"),
            AegiNext.Application.Presets.EffectScriptPreviewSceneBuilder.DefaultStyle(320, 180)), .. presets];
        style = styles.FirstOrDefault(item => item.Id == previous?.Id) ?? styles[0];
        OnPropertyChanged(nameof(Styles));
        OnPropertyChanged(nameof(Style));
        if (previous?.Style != style.Style && IsSample)
        {
            InputChanged?.Invoke();
        }
    }

    internal void ResetParameters()
    {
        if (parameters is not null)
        {
            parameters.Changed -= OnParameterChanged;
            parameters = null;
            RefreshParameterValues();
            OnPropertyChanged(nameof(Parameters));
            OnPropertyChanged(nameof(HasParameters));
            OnPropertyChanged(nameof(CanOpenOptions));
        }
    }

    internal void SetSource(string source)
    {
        var next = new EffectScriptParameterDraftSet(source);
        if (parameters is { } old)
        {
            old.Changed -= OnParameterChanged;
            foreach (var row in next.Rows)
            {
                var previous = old.Rows.FirstOrDefault(item => item.Name == row.Name && item.IsDirty);
                if (previous is not null && previous.Definition.Kind == row.Definition.Kind &&
                    previous.TryGetValue(out var value) && (row.Definition.Options.IsEmpty ||
                    row.Definition.Options.Any(item => item.Value == value)))
                {
                    row.Choose(new(row.Label, value));
                }
            }
        }
        parameters = next;
        parameters.Changed += OnParameterChanged;
        RefreshParameterValues();
        OnPropertyChanged(nameof(Parameters));
        OnPropertyChanged(nameof(HasParameters));
        OnPropertyChanged(nameof(CanOpenOptions));
    }

    private void OnParameterChanged(object? sender, EventArgs e)
    {
        RefreshParameterValues();
        InputChanged?.Invoke();
    }

    private void RefreshParameterValues()
    {
        try
        {
            ParameterValues = parameters is not null && parameters.TryCapture(out var values) ? values : null;
        }
        catch (EffectScriptException)
        {
            // Binding can still reject a draft after the individual fields have parsed.
            ParameterValues = null;
        }
        ParameterValuesChanged?.Invoke();
    }

    internal bool TryGetSampleDuration(out MediaTime time)
    {
        time = MediaTime.Zero;
        if (Duration.Parse() is not { } seconds || seconds is < 0.001m or > 86400m)
        {
            return false;
        }
        time = new(decimal.ToInt64(decimal.Round(seconds * TimeSpan.TicksPerSecond)), TimeSpan.TicksPerSecond);
        return true;
    }

    internal void UpdateTiming(string source, ImmutableDictionary<string, EffectScriptParameterValue> values)
    {
        if (karaoke is null)
        {
            usesKaraoke = EffectScriptParser.Parse(source).UsesKaraokeUnit(values);
            OnPropertyChanged(nameof(Karaoke));
        }
    }

    public bool IsPlaying => playing;
    public bool CanPlay => ready;
    public double Seconds => duration;
    public double Position => position;
    public string PositionLabel => Localization.Format("EffectLibrary.EffectPreviewPosition", Position, Seconds);
    public string PlayLabel => Localization.Get(playing ? "EffectLibrary.EffectPreviewPause" : "EffectLibrary.EffectPreviewPlay");
    public string PlayIcon => playing ? "Pause" : "Play";
    public string? Error => error;
    public bool HasError => !string.IsNullOrWhiteSpace(Error);
    public bool ShowActionHint => showActionHint;

    internal void Show(EffectScriptPreviewSnapshot? state, string? message = null, bool needsAction = false)
    {
        SetProperty(ref showActionHint, needsAction, nameof(ShowActionHint));
        var length = state?.Request?.Input.Options.Duration ?? MediaTime.Zero;
        var time = state?.Position ?? MediaTime.Zero;
        SetProperty(ref duration, (double)length.Numerator / length.Denominator, nameof(Seconds));
        SetProperty(ref position, (double)time.Numerator / time.Denominator, nameof(Position));
        OnPropertyChanged(nameof(PositionLabel));
        if (SetProperty(ref playing, state?.IsPlaying == true, nameof(IsPlaying)))
        {
            OnPropertyChanged(nameof(PlayLabel));
            OnPropertyChanged(nameof(PlayIcon));
        }
        if (SetProperty(ref error, message ?? state?.Error?.Message, nameof(Error)))
        {
            OnPropertyChanged(nameof(HasError));
        }
        SetProperty(ref ready, state?.Request is not null && !HasError, nameof(CanPlay));
    }

    internal void RefreshLanguage()
    {
        OnPropertyChanged(nameof(PlayLabel));
        OnPropertyChanged(nameof(PositionLabel));
    }
}
