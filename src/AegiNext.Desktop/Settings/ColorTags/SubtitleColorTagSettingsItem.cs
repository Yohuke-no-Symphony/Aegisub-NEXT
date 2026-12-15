using AegiNext.Core.Projects;
using AegiNext.Desktop.Editing;
using CommunityToolkit.Mvvm.ComponentModel;
using System.Diagnostics.CodeAnalysis;

namespace AegiNext.Desktop.Settings.ColorTags;

/// <summary>The independent name of the personal color tag is the same as that in the RGB draft.</summary>
public sealed class SubtitleColorTagSettingsItem : ObservableObject, IDisposable
{
    private string name;

    /// <summary>Create an editable draft based on the committed tags.</summary>
    public SubtitleColorTagSettingsItem(SubtitleColorTag tag)
    {
        SubtitleColorTagValidator.Validate(tag);
        Id = tag.Id;
        name = tag.Name;
        _ = ColorHexCodec.TryParse(tag.ColorHex, 1, false, out var color);
        ColorDraft = new(color) { IsAlphaEnabled = false };
        ColorDraft.Changed += OnColorChanged;
    }

    public Guid Id { get; }
    public ColorDraft ColorDraft { get; }
    public string ColorHex => ColorHexCodec.Format(ColorDraft.Value, false);

    [AllowNull]
    public string Name
    {
        get => name;
        set => SetProperty(ref name, value ?? string.Empty);
    }

    private void OnColorChanged(object? sender, EventArgs e)
    {
        OnPropertyChanged(nameof(ColorHex));
    }

    /// <summary>Cancel the subscription for the draft of local colors.</summary>
    public void Dispose()
    {
        ColorDraft.Changed -= OnColorChanged;
    }
}
