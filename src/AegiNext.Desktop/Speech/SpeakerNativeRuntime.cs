using System.Reflection;
using System.Runtime.InteropServices;
using SherpaOnnx;

namespace AegiNext.Desktop.Speech;

internal static class SpeakerNativeRuntime
{
    private static IntPtr library;

    internal static void Initialize()
    {
        var rid = RuntimeInformation.RuntimeIdentifier;
        if (rid is not ("win-x64" or "osx-arm64"))
        {
            throw new PlatformNotSupportedException("Speaker analysis supports Windows x64 and macOS arm64.");
        }
        var directory = Path.Combine(AppContext.BaseDirectory, "tools", "sherpa-onnx", rid);
        var runtime = OperatingSystem.IsWindows() ? "onnxruntime.dll" : "libonnxruntime.dylib";
        var api = OperatingSystem.IsWindows() ? "sherpa-onnx-c-api.dll" : "libsherpa-onnx-c-api.dylib";
        NativeLibrary.Load(Path.Combine(directory, runtime));
        library = NativeLibrary.Load(Path.Combine(directory, api));
        NativeLibrary.SetDllImportResolver(typeof(OfflineSpeakerDiarization).Assembly, Resolve);
        NativeLibrary.SetDllImportResolver(typeof(SpeakerNativeRuntime).Assembly, Resolve);
    }

    private static IntPtr Resolve(string name, Assembly assembly, DllImportSearchPath? searchPath) =>
        name == "sherpa-onnx-c-api" ? library : IntPtr.Zero;

    [DllImport("sherpa-onnx-c-api", CallingConvention = CallingConvention.Cdecl)]
    internal static extern IntPtr SherpaOnnxCreateOfflineSpeechDenoiser(ref OfflineSpeechDenoiserConfig config);

    [DllImport("sherpa-onnx-c-api", CallingConvention = CallingConvention.Cdecl)]
    internal static extern void SherpaOnnxDestroyOfflineSpeechDenoiser(IntPtr handle);

    [DllImport("sherpa-onnx-c-api", CallingConvention = CallingConvention.Cdecl)]
    internal static extern int SherpaOnnxOfflineSpeechDenoiserSetVoiceSample(IntPtr handle, float[] samples, int count, int sampleRate);

    [DllImport("sherpa-onnx-c-api", CallingConvention = CallingConvention.Cdecl)]
    internal static extern IntPtr SherpaOnnxOfflineSpeechDenoiserRun(IntPtr handle, float[] samples, int count, int sampleRate);
}
