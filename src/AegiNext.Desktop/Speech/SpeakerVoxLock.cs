using AegiNext.Core.Timing;
using SherpaOnnx;

namespace AegiNext.Desktop.Speech;

internal sealed class SpeakerVoxLock : IDisposable
{
    internal const int MINIMUM_REFERENCE_SAMPLES = 3 * SpeakerWaveFile.SAMPLE_RATE;

    private readonly IntPtr handle;

    internal static MediaTime MinimumReferenceDuration { get; } = new(MINIMUM_REFERENCE_SAMPLES, SpeakerWaveFile.SAMPLE_RATE);

    internal SpeakerVoxLock(string enroll, string chunk)
    {
        var config = new OfflineSpeechDenoiserConfig();
        config.Model.Voxlock.EnrollModel = enroll;
        config.Model.Voxlock.ChunkModel = chunk;
        config.Model.NumThreads = 2;
        handle = SpeakerNativeRuntime.SherpaOnnxCreateOfflineSpeechDenoiser(ref config);
        if (handle == IntPtr.Zero)
        {
            throw new InvalidDataException("The selected VoxLock model could not be initialized.");
        }
    }

    internal bool Enroll(float[] reference) => reference.Length >= MINIMUM_REFERENCE_SAMPLES &&
        SpeakerNativeRuntime.SherpaOnnxOfflineSpeechDenoiserSetVoiceSample(handle, reference, reference.Length, SpeakerWaveFile.SAMPLE_RATE) == 0;

    internal float[] Isolate(float[] mixture)
    {
        var result = new DenoisedAudio(SpeakerNativeRuntime.SherpaOnnxOfflineSpeechDenoiserRun(handle, mixture, mixture.Length, SpeakerWaveFile.SAMPLE_RATE));
        try
        {
            if (result.SampleRate != SpeakerWaveFile.SAMPLE_RATE || result.NumSamples != mixture.Length)
            {
                throw new InvalidDataException("VoxLock returned audio outside the requested sample grid.");
            }
            return result.Samples;
        }
        finally
        {
            result.Dispose();
        }
    }

    public void Dispose() => SpeakerNativeRuntime.SherpaOnnxDestroyOfflineSpeechDenoiser(handle);
}
