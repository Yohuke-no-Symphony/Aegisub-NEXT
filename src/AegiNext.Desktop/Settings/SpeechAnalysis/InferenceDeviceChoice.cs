using AegiNext.Desktop.I18n;
using AegiNext.Inference;
using CommunityToolkit.Mvvm.ComponentModel;

namespace AegiNext.Desktop.Settings.SpeechAnalysis;

/// <summary>Represents a stable device choice across availability and language changes.</summary>
public sealed class InferenceDeviceChoice : ObservableObject
{
    private BackendCapability? capability;
    private InferenceBackend? resolved;

    internal InferenceDeviceChoice(InferenceBackend? mode)
    {
        Mode = mode;
    }

    internal InferenceBackend? Mode { get; }
    public bool IsEnabled => Mode is null || capability?.IsAvailable == true;
    public string Label => Mode is { } mode ? NameOf(mode) : resolved is { } backend
        ? Localization.Format("Settings.McpSpeechComputeAuto", NameOf(backend))
        : Localization.Get("Settings.InferenceDefault");
    public string? Reason => IsEnabled ? null : Localization.Get(capability?.Reason switch
    {
        "hardware_unavailable" => "Settings.InferenceNoHardware",
        "model_unavailable" or "speech_model_missing" => "Settings.InferenceNoModel",
        "encoder_incompatible" => "Settings.InferenceIncompatible",
        _ when capability?.CanInstall == true => "Settings.InferenceInstall",
        _ => "Settings.InferenceNoRuntime"
    });

    internal void Update(BackendCapability? value, InferenceBackend? automatic)
    {
        capability = value;
        resolved = automatic;
        OnPropertyChanged(nameof(IsEnabled));
        RefreshLanguage();
    }

    internal void RefreshLanguage()
    {
        OnPropertyChanged(nameof(Label));
        OnPropertyChanged(nameof(Reason));
    }

    private static string NameOf(InferenceBackend backend) => Localization.Get(backend switch
    {
        InferenceBackend.CoreML => "Settings.InferenceCoreML",
        InferenceBackend.Npu => "Settings.InferenceNpu",
        InferenceBackend.Gpu => "Settings.McpSpeechComputeGpu",
        _ => "Settings.McpSpeechComputeCpu"
    });
}
