using SherpaOnnx;

namespace AegiNext.Desktop.Speech;

internal sealed class SpeakerVoxLock : IDisposable
{
    private readonly IntPtr handle;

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

    internal bool Enroll(float[] reference) => reference.Length >= SpeakerWaveFile.SAMPLE_RATE * 3 &&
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
