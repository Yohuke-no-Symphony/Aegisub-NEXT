using AegiNext.Desktop.Speech;
using CommunityToolkit.Mvvm.ComponentModel;

namespace AegiNext.Desktop.EffectLibrary.Voices;

/// <summary>A selectable recording in the training dialog, sharing audition state with the sample library.</summary>
public sealed class VoiceTrainingSample : ObservableObject
{
    private readonly Action<VoiceTrainingSample> changed;
    private bool selected;
    private bool locked;

    internal VoiceTrainingSample(VoiceSampleRow sample, bool included, Action<VoiceTrainingSample> changed)
    {
        Sample = sample;
        this.changed = changed;
        IsEligible = SpeakerVoiceTrainingService.IsEligible(sample.Clip);
        selected = included && IsEligible;
    }

    public VoiceSampleRow Sample { get; }
    public bool IsEligible { get; }
    public bool CanSelect => IsEligible && !locked;
    internal void SetLocked(bool value) => SetProperty(ref locked, value, nameof(CanSelect));
    public bool IsSelected
    {
        get => selected;
        set
        {
            if (CanSelect && SetProperty(ref selected, value))
            {
                changed(this);
            }
        }
    }
}
