using AegiNext.Core.Timing;
using SherpaOnnx;

namespace AegiNext.Desktop.Speech;

internal sealed class SpeakerVoxLock : IVoxLockRuntime, IDisposable
{
    internal const int MINIMUM_REFERENCE_SAMPLES = SpeakerVoiceTraining.MINIMUM_REFERENCE_SAMPLES;

    private readonly IntPtr handle;
    private readonly SpeakerExecution execution;

    internal static MediaTime MinimumReferenceDuration { get; } = SpeakerVoiceTraining.MinimumReferenceDuration;

    internal SpeakerVoxLock(string enroll, string chunk, SpeakerExecution execution)
    {
        this.execution = execution;
        var config = new OfflineSpeechDenoiserConfig();
        config.Model.Voxlock.EnrollModel = enroll;
        config.Model.Voxlock.ChunkModel = chunk;
        config.Model.NumThreads = 2;
        config.Model.Provider = "cpu";
        handle = SpeakerNativeRuntime.SherpaOnnxCreateOfflineSpeechDenoiser(ref config);
        if (handle == IntPtr.Zero)
        {
            throw new InvalidDataException("The selected VoxLock model could not be initialized.");
        }
    }

    public bool Enroll(float[] reference) => reference.Length >= MINIMUM_REFERENCE_SAMPLES &&
        SpeakerNativeRuntime.SherpaOnnxOfflineSpeechDenoiserSetVoiceSample(handle, reference, reference.Length, SpeakerWaveFile.SAMPLE_RATE) == 0;

    public float[] Isolate(float[] mixture)
    {
        var result = new DenoisedAudio(SpeakerNativeRuntime.SherpaOnnxOfflineSpeechDenoiserRun(handle, mixture, mixture.Length, SpeakerWaveFile.SAMPLE_RATE));
        try
        {
            if (result.SampleRate != SpeakerWaveFile.SAMPLE_RATE || result.NumSamples != mixture.Length)
            {
                throw new InvalidDataException("VoxLock returned audio outside the requested sample grid.");
            }
            execution.RecordNative(SpeakerExecution.EXTRACTION);
            return result.Samples;
        }
        finally
        {
            result.Dispose();
        }
    }

    public void Dispose() => SpeakerNativeRuntime.SherpaOnnxDestroyOfflineSpeechDenoiser(handle);
}
