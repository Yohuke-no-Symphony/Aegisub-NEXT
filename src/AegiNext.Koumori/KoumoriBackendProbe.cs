using System.Text.Json;
using AegiNext.Inference;

namespace AegiNext.Koumori;

/// <summary>Checks package metadata and the installed providers without opening any ONNX model.</summary>
public static class KoumoriBackendProbe
{
    /// <summary>Returns available devices for a local Koumori package.</summary>
    public static IReadOnlyList<BackendCapability> GetCapabilities(string modelDirectory)
    {
        if (HasModel(modelDirectory))
        {
            return OnnxBackendProbe.GetCapabilities();
        }
        return Enum.GetValues<InferenceBackend>().Select(backend => backend == InferenceBackend.Cpu
            ? new BackendCapability(backend, true)
            : new BackendCapability(backend, false, OnnxBackendProbe.HasDevice(backend) ? "model_unavailable" : "hardware_unavailable"))
            .ToArray();
    }

    private static bool HasModel(string directory)
    {
        if (string.IsNullOrWhiteSpace(directory))
        {
            return false;
        }
        try
        {
            var path = new FileInfo(Path.Combine(directory, "manifest.json"));
            if (!path.Exists || path.LinkTarget is not null)
            {
                return false;
            }
            var manifest = KoumoriModelPackage.Deserialize<KoumoriManifest>(File.ReadAllBytes(path.FullName));
            return manifest.SchemaVersion is 1 or 2 or 3 && Exists(manifest.ModelFile)
                && Exists(manifest.FrontendFile) && Exists(manifest.DecoderFile)
                && (manifest.SchemaVersion == 1 || Exists(manifest.EncoderFile)
                    && Exists(manifest.EncoderFrontendFile) && Exists(manifest.EncoderLicenseFile))
                && (manifest.SchemaVersion != 3 || Exists(manifest.SnapModelFile));
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or InvalidDataException
                                     or ArgumentException or JsonException or NotSupportedException)
        {
            return false;
        }

        bool Exists(string? name)
        {
            if (string.IsNullOrWhiteSpace(name) || name != Path.GetFileName(name) || name.Contains(':') || name.Contains('\\'))
            {
                return false;
            }
            var file = new FileInfo(Path.Combine(directory, name));
            return file.Exists && file.LinkTarget is null && file.Length > 0;
        }
    }
}
