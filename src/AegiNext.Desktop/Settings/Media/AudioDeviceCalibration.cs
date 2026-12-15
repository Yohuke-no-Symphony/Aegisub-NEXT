using AegiNext.Core.Timing;
using AegiNext.Media.Audio;
using System.Text.Json.Serialization;

namespace AegiNext.Desktop.Settings.Media;

/// <summary>It is used only for the additional delay of the local output link. A positive value indicates that the sound is heard later than the position reported by the system.</summary>
public sealed record AudioDeviceCalibration(string DeviceId, string Backend, int SampleRate, int Channels,
    int ExtraDelayMilliseconds)
{
    /// <summary>Calibration is performed based on the device, backend conditions, and actual output format. It is not allowed to reuse values from another output link.</summary>
    public bool Matches(AudioOutputClockSnapshot clock)
    {
        return DeviceId == clock.DeviceId && Backend == clock.Backend && SampleRate == clock.SampleRate && Channels == clock.Channels;
    }

    [JsonIgnore]
    public MediaTime Delay => new(ExtraDelayMilliseconds, 1000);

    /// <summary>Verifies the identity of the device, output format, and bounded millisecond calibration.</summary>
    public void Validate()
    {
        if (string.IsNullOrWhiteSpace(DeviceId) || DeviceId.Length > 512 || string.IsNullOrWhiteSpace(Backend) ||
            Backend.Length > 64 || SampleRate is < 8000 or > 384000 || Channels is < 1 or > 64 ||
            ExtraDelayMilliseconds is < -1000 or > 1000)
        {
            throw new InvalidDataException("The audio device calibration is invalid.");
        }
    }
}
