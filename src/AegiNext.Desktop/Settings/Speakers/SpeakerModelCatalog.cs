using AegiNext.Application.Speakers;

namespace AegiNext.Desktop.Settings.Speakers;

internal static class SpeakerModelCatalog
{
    internal static int EmbeddingDimension(string modelId) => modelId switch
    {
        "eres2net-base" => 512,
        "campplus-zh-en" => 192,
        _ => 0
    };

    internal static bool IsCompatible(SpeakerVoiceModel model, SpeakerModelPackage? package) =>
        package is { Kind: SpeakerModelKind.EMBEDDING } && model.Compatibility ==
            new SpeakerVoiceModelCompatibility(package.Id, package.Files[0].Sha256, EmbeddingDimension(package.Id));

    private const string SEGMENTATION = "https://huggingface.co/csukuangfj/sherpa-onnx-pyannote-segmentation-3-0/resolve/9403a6902bb58e3d5ae8c7e77c3422de279db2e0/";
    private const string EMBEDDING = "https://github.com/k2-fsa/sherpa-onnx/releases/download/speaker-recongition-models/";
    private const string VOXLOCK = "https://github.com/arbazsiddiqui/voxlock/releases/download/sherpa-onnx-models-v2/";
    private static readonly SpeakerModelFile enrollment = new("voxlock_enroll.onnx", VOXLOCK + "voxlock_enroll.onnx",
        21_024_406, "850ed19ec52ff80421e4746b0028647f36ffba4997ab776b5180c49bd948f41e");

    internal static readonly IReadOnlyList<SpeakerModelPackage> Packages = Array.AsReadOnly<SpeakerModelPackage>(
    [
        new(SpeakerModelKind.SEGMENTATION, "pyannote-3.0", "pyannote 3.0", new SpeakerModelFile("model.onnx",
            SEGMENTATION + "model.onnx", 5_992_913, "220ad67ca923bef2fa91f2390c786097bf305bceb5e261d4af67b38e938e1079")),
        new(SpeakerModelKind.SEGMENTATION, "pyannote-3.0-int8", "pyannote 3.0 · int8", new SpeakerModelFile("model.int8.onnx",
            SEGMENTATION + "model.int8.onnx", 1_540_506, "d582f4b4c6b48205de7e0643c57df0df5615a3c176189be3fc461e9d18827b5d")),
        new(SpeakerModelKind.EMBEDDING, "campplus-zh-en", "3D-Speaker CAM++", new SpeakerModelFile("embedding.onnx",
            EMBEDDING + "3dspeaker_speech_campplus_sv_zh_en_16k-common_advanced.onnx",
            28_281_165, "53cab20ba8f2eb2f6e2d89ecc18e88ef3222169b61b4419cbc13666744a4574b")),
        new(SpeakerModelKind.EMBEDDING, "eres2net-base", "3D-Speaker ERes2Net", new SpeakerModelFile("embedding.onnx",
            EMBEDDING + "3dspeaker_speech_eres2net_base_sv_zh-cn_3dspeaker_16k.onnx",
            39_593_762, "f1ee61be04000b50392a63442e5dd9feaea7e81dddd494d3647cf1c3d88a1498")),
        new(SpeakerModelKind.EXTRACTION, "voxlock-v2-int8", "VoxLock v2 · int8", enrollment,
            new("voxlock_chunk_int8.onnx", VOXLOCK + "voxlock_chunk_int8.onnx", 56_561_266,
                "2d1716a0df324188ec43e134ec72ba22d8ae13a7f2ce3a976a81113db844a65a")),
        new(SpeakerModelKind.EXTRACTION, "voxlock-v2", "VoxLock v2 · float32", enrollment,
            new("voxlock_chunk.onnx", VOXLOCK + "voxlock_chunk.onnx", 77_789_627,
                "8d419ac6e614be47b10bb19e9e9cc6a777f1136a1fa65d2b48bdc43a53cc8188"))
    ]);
}
