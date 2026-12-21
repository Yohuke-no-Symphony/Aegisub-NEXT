using System.Diagnostics;
using AegiNext.Inference;
using Microsoft.ML.OnnxRuntime;

namespace AegiNext.Koumori;

/// <summary>Matches installed ONNX providers with compatible hardware without compiling a model.</summary>
public static class OnnxBackendProbe
{
    private const string CORE_ML = "CoreMLExecutionProvider";
    private const string DIRECT_ML = "DmlExecutionProvider";
    private const string CUDA = "CUDAExecutionProvider";
    private const string OPEN_VINO = "OpenVINOExecutionProvider";
    private const string VITIS_AI = "VitisAIExecutionProvider";
    private static readonly Lock registration = new();
    private static readonly HashSet<string> registeredLibraries = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Lists the supported backends and stable reasons for unavailable hardware or providers.</summary>
    public static IReadOnlyList<BackendCapability> GetCapabilities()
    {
        return [Check(InferenceBackend.Npu), Check(InferenceBackend.CoreML), Check(InferenceBackend.Gpu), new(InferenceBackend.Cpu, true)];
    }

    internal static string Configure(InferenceBackend backend, SessionOptions options, string? coreMLCache = null)
    {
        if (backend == InferenceBackend.Cpu)
        {
            return "CPUExecutionProvider";
        }
        if (!HasDevice(backend))
        {
            throw new InferenceBackendException($"No supported {backend} device is available.");
        }

        lock (registration)
        {
            var environment = OrtEnv.Instance();
            if (OperatingSystem.IsWindows())
            {
                RegisterProviders(environment);
            }
            var providers = environment.GetAvailableProviders();
            if (backend == InferenceBackend.CoreML && providers.Contains(CORE_ML))
            {
                var settings = new Dictionary<string, string>
                {
                    ["ModelFormat"] = "MLProgram",
                    ["MLComputeUnits"] = "ALL"
                };
                if (coreMLCache is not null)
                {
                    settings["ModelCacheDirectory"] = coreMLCache;
                }
                options.AppendExecutionProvider("CoreML", settings);
                return CORE_ML;
            }
            if (backend == InferenceBackend.Gpu)
            {
                options.EnableMemoryPattern = false;
                options.ExecutionMode = ExecutionMode.ORT_SEQUENTIAL;
            }
            var device = environment.GetEpDevices().FirstOrDefault(candidate => Matches(candidate, backend));
            if (device is not null)
            {
                options.AppendExecutionProvider(environment, [device], new Dictionary<string, string>());
                return device.EpName;
            }
            if (backend == InferenceBackend.Npu && InferenceHardware.HasIntelNpu && providers.Contains(OPEN_VINO))
            {
                options.AppendExecutionProvider_OpenVINO("NPU");
                return OPEN_VINO;
            }
            if (backend == InferenceBackend.Npu && InferenceHardware.HasAmdNpu && providers.Contains(VITIS_AI))
            {
                options.AppendExecutionProvider("VitisAI", new());
                return VITIS_AI;
            }
            if (backend == InferenceBackend.Gpu && providers.Contains(DIRECT_ML))
            {
                options.AppendExecutionProvider_DML();
                return DIRECT_ML;
            }
            if (backend == InferenceBackend.Gpu && providers.Contains(CUDA))
            {
                options.AppendExecutionProvider_CUDA();
                return CUDA;
            }
        }
        throw new InferenceBackendException($"ONNX Runtime has no supported {backend} provider.");
    }

    internal static bool IsProviderError(Exception error) =>
        error is OnnxRuntimeException or DllNotFoundException or EntryPointNotFoundException or BadImageFormatException
            or TypeInitializationException or NotSupportedException or IOException or UnauthorizedAccessException;

    private static BackendCapability Check(InferenceBackend backend)
    {
        if (!HasDevice(backend))
        {
            return new(backend, false, "hardware_unavailable");
        }
        try
        {
            using var options = new SessionOptions();
            Configure(backend, options);
            return new(backend, true);
        }
        catch (Exception error) when (IsProviderError(error) || error is InferenceBackendException)
        {
            return new(backend, false, "provider_unavailable");
        }
    }

    internal static bool HasDevice(InferenceBackend backend) => backend switch
    {
        InferenceBackend.Npu => OperatingSystem.IsWindows() && InferenceHardware.HasNpu,
        InferenceBackend.Gpu => OperatingSystem.IsWindows() && InferenceHardware.HasGpu,
        InferenceBackend.CoreML => InferenceHardware.IsAppleSilicon,
        _ => false
    };

    private static bool Matches(OrtEpDevice device, InferenceBackend backend)
    {
        var hardware = device.HardwareDevice;
        return (backend, hardware.Type, device.EpName) switch
        {
            (InferenceBackend.Npu, OrtHardwareDeviceType.NPU, OPEN_VINO) =>
                hardware.VendorId == 0x8086 && InferenceHardware.HasIntelNpu,
            (InferenceBackend.Npu, OrtHardwareDeviceType.NPU, VITIS_AI) =>
                hardware.VendorId is 0x1022 or 0x1002 && InferenceHardware.HasAmdNpu,
            (InferenceBackend.Gpu, OrtHardwareDeviceType.GPU, DIRECT_ML or CUDA or OPEN_VINO or "NvTensorRTRTXExecutionProvider") => true,
            _ => false
        };
    }

    private static void RegisterProviders(OrtEnv environment)
    {
        var directories = new[] { AppContext.BaseDirectory, Path.Combine(AppContext.BaseDirectory, "runtimes", "win-x64", "native") };
        string[] plugins = ["onnxruntime_providers_openvino.dll", "onnxruntime_providers_vitisai.dll", "onnxruntime_providers_dml.dll"];
        var bundled = directories.SelectMany(directory => plugins.Select(plugin => Path.Combine(directory, plugin)));
        foreach (var path in bundled.Concat(InferenceHardware.GetProviderPaths()))
        {
            if (!Path.IsPathFullyQualified(path) || !File.Exists(path) || registeredLibraries.Contains(path))
            {
                continue;
            }
            try
            {
                environment.RegisterExecutionProviderLibrary(Path.GetFileNameWithoutExtension(path), path);
                registeredLibraries.Add(path);
            }
            catch (Exception error) when (IsProviderError(error))
            {
                Trace.TraceWarning("Could not register ONNX provider {0}: {1}", Path.GetFileName(path), error.Message);
            }
        }
    }
}
