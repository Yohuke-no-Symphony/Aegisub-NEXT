namespace AegiNext.Core.Projects;

/// <summary>字幕说话人的稳定身份和工程内独立保存的显示信息。</summary>
public sealed record ProjectSpeaker
{
    public Guid Id { get; init; } = Guid.NewGuid();
    public string Name { get; init; } = string.Empty;
    public string Color { get; init; } = "#648ACB";

    /// <summary>校验说话人身份、轨道可显示的名称及不透明 sRGB 色值。</summary>
    public void Validate()
    {
        if (Id == Guid.Empty || string.IsNullOrWhiteSpace(Name) || Name.Length > 128 || Name.Any(char.IsControl) ||
            Color is not { Length: 7 } || Color[0] != '#' || !Color.Skip(1).All(char.IsAsciiHexDigit))
        {
            throw new InvalidDataException("The speaker ID, name, or color is invalid.");
        }
        ProjectValidator.ValidateText(Name);
    }
}
