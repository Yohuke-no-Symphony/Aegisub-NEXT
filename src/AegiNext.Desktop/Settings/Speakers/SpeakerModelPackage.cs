namespace AegiNext.Desktop.Settings.Speakers;

/// <summary>Identifies a matched set of sherpa-onnx weights in the settings catalog.</summary>
public sealed class SpeakerModelPackage
{
    internal SpeakerModelPackage(SpeakerModelKind kind, string id, string name, params SpeakerModelFile[] files)
    {
        Kind = kind;
        Id = id;
        Name = name;
        Files = Array.AsReadOnly(files);
    }

    internal SpeakerModelKind Kind { get; }
    internal string Id { get; }
    internal IReadOnlyList<SpeakerModelFile> Files { get; }
    internal long ByteLength => Files.Sum(file => file.Length);
    public string Name { get; }
}
