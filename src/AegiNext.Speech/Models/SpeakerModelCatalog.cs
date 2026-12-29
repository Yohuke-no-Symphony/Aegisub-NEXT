using AegiNext.Application.Speakers;

namespace AegiNext.Speech;

public static class SpeakerModelCatalog
{
    public const string CAM_PLUS_ID = "campplus-zh-en";

    public static int EmbeddingDimension(string modelId) => modelId switch
    {
        CAM_PLUS_ID => 192,
        _ => 0
    };

    public static bool IsCompatible(SpeakerVoiceModel model, SpeakerModelPackage? package) =>
        package is { Kind: SpeakerModelKind.EMBEDDING } && model.Compatibility ==
            new SpeakerVoiceModelCompatibility(package.Id, package.Files[0].Sha256, EmbeddingDimension(package.Id));

    private const string NEMOTRON = "https://huggingface.co/tdavis9/lor-weaver-nemotron3-diarization-onnx/resolve/main/";
    private const string EMBEDDING = "https://github.com/k2-fsa/sherpa-onnx/releases/download/speaker-recongition-models/";
    private const string VOXLOCK = "https://github.com/arbazsiddiqui/voxlock/releases/download/sherpa-onnx-models-v2/";
    private static readonly SpeakerModelFile enrollment = new("voxlock_enroll.onnx", VOXLOCK + "voxlock_enroll.onnx",
        21_024_406, "850ed19ec52ff80421e4746b0028647f36ffba4997ab776b5180c49bd948f41e");

    public static readonly SpeakerModelPackage Nemotron = new(SpeakerModelKind.SEGMENTATION, "nemotron3",
        "Nemotron 3 Diarization", new SpeakerModelFile("nemotron3-diar-step-offline.onnx",
            NEMOTRON + "nemotron3-diar-step-offline.onnx", 397_889_899,
            "d4489043be6e677a266837b4be1bdd5c31a3b059a0b6ddeb4d531d0e6083c01e"))
        { InApplicationDirectory = true };

    // These two local exports share an input contract. The upstream checkpoints are not ONNX files.
    public static readonly SpeakerModelFile SondNetwork = new("sond.onnx", null, 76_417_530,
        "4c8d9608ecfbff6bb37cd36172ef8a38e3f49b3bc7ca21109f9bef923d8c0f23");
    public static readonly SpeakerModelFile SondEncoder = new("sv.onnx", null, 22_220_167,
        "557ff70462b95dbff0035701e1ca5e44f263c7ee1c8faaade77a5ef9a0564203");
    public static readonly SpeakerModelPackage Sond = new(SpeakerModelKind.OVERLAP, "sond",
        "SOND + SV", SondNetwork, SondEncoder) { InApplicationDirectory = true };

    public static readonly IReadOnlyList<SpeakerModelPackage> Packages = Array.AsReadOnly<SpeakerModelPackage>(
    [
        Nemotron,
        Sond,
        new(SpeakerModelKind.EMBEDDING, CAM_PLUS_ID, "3D-Speaker CAM++", new SpeakerModelFile("embedding.onnx",
            EMBEDDING + "3dspeaker_speech_campplus_sv_zh_en_16k-common_advanced.onnx",
            28_281_165, "53cab20ba8f2eb2f6e2d89ecc18e88ef3222169b61b4419cbc13666744a4574b")),
        new(SpeakerModelKind.EXTRACTION, "voxlock-v2-int8", "VoxLock v2 · int8", enrollment,
            new("voxlock_chunk_int8.onnx", VOXLOCK + "voxlock_chunk_int8.onnx", 56_561_266,
                "2d1716a0df324188ec43e134ec72ba22d8ae13a7f2ce3a976a81113db844a65a")),
        new(SpeakerModelKind.EXTRACTION, "voxlock-v2", "VoxLock v2 · float32", enrollment,
            new("voxlock_chunk.onnx", VOXLOCK + "voxlock_chunk.onnx", 77_789_627,
                "8d419ac6e614be47b10bb19e9e9cc6a777f1136a1fa65d2b48bdc43a53cc8188"))
    ]);

    public static string ApplicationModelsDirectory => Path.Combine(AppContext.BaseDirectory, "models");

    // Check before decoding, even for cached audio or when there may be no overlaps.
    // The workers verify SHA-256 when they actually open each network.
    public static void RequireAnalysisWeights(string? directory = null, Func<string, string>? localize = null)
    {
        directory ??= ApplicationModelsDirectory;
        Require(Nemotron, "SpeechAnalysis.NemotronMissing");
        Require(Sond, "SpeechAnalysis.SondMissing");

        void Require(SpeakerModelPackage package, string message)
        {
            var missing = package.Files.Where(file => !IsComplete(Path.Combine(directory, package.Id, file.Name), file))
                .Select(file => file.Name).ToArray();
            if (missing.Length > 0)
            {
                var format = localize?.Invoke(message) ?? $"Missing or incomplete {package.Name} model: {{0}}.";
                throw new InvalidOperationException(string.Format(format, string.Join(", ", missing)));
            }
        }
    }

    public static bool IsComplete(string path, SpeakerModelFile file)
    {
        var info = new FileInfo(path);
        return info.Exists && info.Length == file.Length;
    }
}
