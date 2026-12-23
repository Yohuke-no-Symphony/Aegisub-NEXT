namespace AegiNext.Speech;

/// <summary>Identifies a matched set of sherpa-onnx weights in the settings catalog.</summary>
public sealed class SpeakerModelPackage
{
    public SpeakerModelPackage(SpeakerModelKind kind, string id, string name, params SpeakerModelFile[] files)
    {
        Kind = kind;
        Id = id;
        Name = name;
        Files = Array.AsReadOnly(files);
    }

    public SpeakerModelKind Kind { get; }
    public string Id { get; }
    public IReadOnlyList<SpeakerModelFile> Files { get; }
    public long ByteLength => Files.Sum(file => file.Length);
    public string Name { get; }
}
