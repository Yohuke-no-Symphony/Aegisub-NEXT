using AegiNext.Desktop.Settings.Media;

namespace AegiNext.Desktop.Settings;

/// <summary>Personal delayed calibration committed for the current output device.</summary>
public sealed class SettingsAudioCalibrationChangedEventArgs(AudioDeviceCalibration calibration) : EventArgs
{
    public AudioDeviceCalibration Calibration { get; } = calibration;
}
