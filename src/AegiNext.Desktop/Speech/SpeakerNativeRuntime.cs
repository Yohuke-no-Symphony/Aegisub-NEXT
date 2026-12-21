using System.Reflection;
using System.Runtime.InteropServices;
using AegiNext.Inference;
using Microsoft.ML.OnnxRuntime;
using SherpaOnnx;

namespace AegiNext.Desktop.Speech;

internal static class SpeakerNativeRuntime
{
    private const uint SHERPA_ORT_API_VERSION = 28;
    private static IntPtr library;

    private static string RuntimeDirectory => Path.Combine(AppContext.BaseDirectory, "tools", "sherpa-onnx", RuntimeInformation.RuntimeIdentifier);
    private static string RuntimePath => Path.Combine(RuntimeDirectory, OperatingSystem.IsWindows() ? "onnxruntime.dll" : "libonnxruntime.dylib");
    private static string ApiPath => Path.Combine(RuntimeDirectory, OperatingSystem.IsWindows() ? "sherpa-onnx-c-api.dll" : "libsherpa-onnx-c-api.dylib");
    internal static bool IsInstalled => RuntimeInformation.RuntimeIdentifier is "win-x64" or "osx-arm64" &&
        File.Exists(RuntimePath) && File.Exists(ApiPath);

    internal static void Initialize(InferenceBackend backend)
    {
        var rid = RuntimeInformation.RuntimeIdentifier;
        if (rid is not ("win-x64" or "osx-arm64"))
        {
            throw new PlatformNotSupportedException("Speaker analysis supports Windows x64 and macOS arm64.");
        }
        try
        {
            if (OperatingSystem.IsWindows() && backend != InferenceBackend.Cpu)
            {
                // Bind sherpa and the managed embedding session to one ABI-compatible ORT in this worker.
                _ = OrtEnv.Instance().GetAvailableProviders();
                if (!HasCompatibleWindowsApi())
                {
                    throw new InferenceBackendException("The installed ONNX runtime is incompatible with the speaker model loader.");
                }
            }
            else
            {
                var runtime = NativeLibrary.Load(RuntimePath);
                if (backend == InferenceBackend.CoreML &&
                    !NativeLibrary.TryGetExport(runtime, "OrtSessionOptionsAppendExecutionProvider_CoreML", out _))
                {
                    throw new InferenceBackendException("The speaker runtime does not include Core ML.");
                }
            }
            library = NativeLibrary.Load(ApiPath);
        }
        catch (Exception error) when (backend != InferenceBackend.Cpu &&
            error is TypeInitializationException or DllNotFoundException or BadImageFormatException or EntryPointNotFoundException or OnnxRuntimeException)
        {
            throw new InferenceBackendException($"Failed to load the speaker runtime for {backend}.", error);
        }
        NativeLibrary.SetDllImportResolver(typeof(OfflineSpeakerDiarization).Assembly, Resolve);
        NativeLibrary.SetDllImportResolver(typeof(SpeakerNativeRuntime).Assembly, Resolve);
    }

    private static IntPtr Resolve(string name, Assembly assembly, DllImportSearchPath? searchPath) =>
        name == "sherpa-onnx-c-api" ? library : IntPtr.Zero;

    internal static unsafe bool HasCompatibleWindowsApi()
    {
        // sherpa 2.0.4 imports OrtGetApiBase by ordinal 1 and ships with ORT 1.28.
        var module = GetModuleHandle("onnxruntime.dll");
        if (module == IntPtr.Zero || !NativeLibrary.TryGetExport(module, "OrtGetApiBase", out var getApiBase) ||
            getApiBase != GetProcAddress(module, 1))
        {
            return false;
        }
        var apiBase = ((delegate* unmanaged<IntPtr>)getApiBase)();
        if (apiBase == IntPtr.Zero)
        {
            return false;
        }
        var getApi = (delegate* unmanaged<uint, IntPtr>)Marshal.ReadIntPtr(apiBase);
        return getApi != null && getApi(SHERPA_ORT_API_VERSION) != IntPtr.Zero;
    }

    [DllImport("kernel32.dll", EntryPoint = "GetModuleHandleW", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern IntPtr GetModuleHandle(string moduleName);

    [DllImport("kernel32.dll", ExactSpelling = true)]
    private static extern IntPtr GetProcAddress(IntPtr module, IntPtr ordinal);

    [DllImport("sherpa-onnx-c-api", CallingConvention = CallingConvention.Cdecl)]
    internal static extern IntPtr SherpaOnnxCreateOfflineSpeechDenoiser(ref OfflineSpeechDenoiserConfig config);

    [DllImport("sherpa-onnx-c-api", CallingConvention = CallingConvention.Cdecl)]
    internal static extern void SherpaOnnxDestroyOfflineSpeechDenoiser(IntPtr handle);

    [DllImport("sherpa-onnx-c-api", CallingConvention = CallingConvention.Cdecl)]
    internal static extern int SherpaOnnxOfflineSpeechDenoiserSetVoiceSample(IntPtr handle, float[] samples, int count, int sampleRate);

    [DllImport("sherpa-onnx-c-api", CallingConvention = CallingConvention.Cdecl)]
    internal static extern IntPtr SherpaOnnxOfflineSpeechDenoiserRun(IntPtr handle, float[] samples, int count, int sampleRate);
}
