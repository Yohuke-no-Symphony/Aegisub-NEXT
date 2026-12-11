using System.Globalization;
using AegiNext.Desktop.I18n;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.VisualTree;

namespace AegiNext.Desktop.Panels.SpeechAnalysis;

internal sealed class SpeechAnalysisRunButton : Button
{
    public static readonly StyledProperty<bool> IsRunningProperty =
        AvaloniaProperty.Register<SpeechAnalysisRunButton, bool>(nameof(IsRunning));
    public static readonly StyledProperty<bool> IsCancellingProperty =
        AvaloniaProperty.Register<SpeechAnalysisRunButton, bool>(nameof(IsCancelling));
    public static readonly StyledProperty<string?> StageProperty =
        AvaloniaProperty.Register<SpeechAnalysisRunButton, string?>(nameof(Stage));
    public static readonly StyledProperty<double?> FractionProperty =
        AvaloniaProperty.Register<SpeechAnalysisRunButton, double?>(nameof(Fraction));
    public static readonly DirectProperty<SpeechAnalysisRunButton, double> FillWidthProperty =
        AvaloniaProperty.RegisterDirect<SpeechAnalysisRunButton, double>(nameof(FillWidth), button => button.FillWidth);
    public static readonly DirectProperty<SpeechAnalysisRunButton, string> StatusProperty =
        AvaloniaProperty.RegisterDirect<SpeechAnalysisRunButton, string>(nameof(Status), button => button.Status);

    private double fillWidth;
    private string status = string.Empty;

    public bool IsRunning
    {
        get => GetValue(IsRunningProperty);
        set => SetValue(IsRunningProperty, value);
    }

    public bool IsCancelling
    {
        get => GetValue(IsCancellingProperty);
        set => SetValue(IsCancellingProperty, value);
    }

    public string? Stage
    {
        get => GetValue(StageProperty);
        set => SetValue(StageProperty, value);
    }

    public double? Fraction
    {
        get => GetValue(FractionProperty);
        set => SetValue(FractionProperty, value);
    }

    public double FillWidth => fillWidth;
    public string Status => status;

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        Localization.LanguageChanged += OnLanguageChanged;
        RefreshStatus();
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        Localization.LanguageChanged -= OnLanguageChanged;
        base.OnDetachedFromVisualTree(e);
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == IsRunningProperty || change.Property == IsCancellingProperty)
        {
            PseudoClasses.Set(":running", IsRunning);
            PseudoClasses.Set(":cancelling", IsCancelling);
        }
        if (change.Property == FractionProperty || change.Property == BoundsProperty)
        {
            SetAndRaise(FillWidthProperty, ref fillWidth, Math.Max(0, Bounds.Width - 2) * Normalize(Fraction));
        }
        if (change.Property == IsRunningProperty || change.Property == IsCancellingProperty ||
            change.Property == StageProperty || change.Property == FractionProperty)
        {
            RefreshStatus();
        }
    }

    private void RefreshStatus()
    {
        var label = Localization.Get(IsCancelling ? "SpeechAnalysis.ProgressCancelling" : Stage ?? "SpeechAnalysis.ProgressQueued");
        var text = IsCancelling || Fraction is null
            ? label : $"{label} {Normalize(Fraction).ToString("P0", CultureInfo.CurrentCulture)}";
        SetAndRaise(StatusProperty, ref status, text);
        AutomationProperties.SetName(this, IsRunning
            ? IsCancelling ? label : Localization.Get("Workbench.Cancel")
            : Localization.Get("Koumori.Run"));
        AutomationProperties.SetHelpText(this, IsRunning ? text : null);
    }

    private void OnLanguageChanged(object? sender, EventArgs e) => RefreshStatus();

    private static double Normalize(double? fraction) =>
        fraction is { } value && double.IsFinite(value) ? Math.Clamp(value, 0, 1) : 0;
}
