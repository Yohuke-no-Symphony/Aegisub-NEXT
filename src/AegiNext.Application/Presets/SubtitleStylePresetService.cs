using System.Collections.Immutable;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using AegiNext.Core.Fonts;
using AegiNext.Core.Presets;
using AegiNext.Core.Projects;

namespace AegiNext.Application.Presets;

/// <summary>Capture the style parameters and the project font families they reference, and prepare styles that do not hold references to project fonts.</summary>
public static class SubtitleStylePresetService
{
    /// <summary>Save the snapshot of style parameters; capture the entire font family when only the project font is referenced. Clearly indicate failures when the project font is missing or the summary does not match.</summary>
    public static async Task<CapturedSubtitleStyle> CaptureAsync(string name, SubtitleStyle style, ProjectDocument project,
        string projectDirectory, IFontFamilySource fontSource, Guid? id = null, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(fontSource);
        ArgumentNullException.ThrowIfNull(style);
        ArgumentException.ThrowIfNullOrWhiteSpace(projectDirectory);
        cancellationToken.ThrowIfCancellationRequested();
        ProjectValidator.Validate(project);
        ProjectValidator.ValidateSubtitleStyle(style);
        var preset = new SubtitleStylePreset(id ?? Guid.NewGuid(), name, style with { FontAssetId = null });
        SubtitleStylePresetValidator.Validate(preset);
        if (style.FontAssetId is not { } fontId)
        {
            return new(preset, []);
        }
        var asset = project.Assets.FirstOrDefault(item => item.Id == fontId && item.Kind == ProjectAssetKind.FONT) ??
            throw new InvalidDataException("The font used for the referenced item does not exist.");
        var path = ProjectAssetLocation.Resolve(asset, projectDirectory);
        var bytes = await PresetFileReader.ReadAsync(path, FontFamilyBundleValidator.MAXIMUM_FONT_BYTES, cancellationToken).ConfigureAwait(false);
        var digest = Convert.ToHexStringLower(SHA256.HashData(bytes));
        if (asset.Sha256 is { } expected && !string.Equals(digest, expected, StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidDataException("The font used for the project does not match the SHA-256 specified in the records.");
        }
        var primary = new EmbeddedSubtitleFont(Path.GetFileName(path), digest, ImmutableCollectionsMarshal.AsImmutableArray(bytes));
        var family = await fontSource.CaptureAsync(style.FontFamily, primary, cancellationToken).ConfigureAwait(false);
        FontFamilyBundleValidator.Validate(family);
        preset = preset with { Style = preset.Style with { FontFamily = family.FamilyName } };
        SubtitleStylePresetValidator.Validate(preset);
        return new(preset, [family]);
    }

    /// <summary>Apply the installed portable style to the selected subtitle. The font will no longer be copied to the project resources.</summary>
    public static async Task<ProjectDocument> ApplyAsync(SubtitleStylePreset preset, ProjectDocument project,
        string projectDirectory, IEnumerable<Guid> subtitleIds, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(subtitleIds);
        var selection = subtitleIds.ToHashSet();
        ProjectValidator.Validate(project);
        if (project.Subtitles.Count(line => selection.Contains(line.Id)) != selection.Count)
        {
            throw new InvalidDataException("There are no subtitles that need to be applied to.");
        }
        var prepared = await PrepareAsync(preset, project, projectDirectory, cancellationToken).ConfigureAwait(false);
        if (selection.Count == 0)
        {
            return project;
        }
        var rebased = SubtitleStyleReplacement.Apply(prepared.Project, selection, prepared.Style);
        var result = rebased with
        {
            Subtitles = rebased.Subtitles.Select(line => selection.Contains(line.Id)
                ? line with { StyleName = preset.Name, StylePresetId = preset.Id } : line).ToImmutableArray()
        };
        ProjectValidator.Validate(result);
        return result;
    }

    /// <summary>Prepare the styles that will be parsed using the application's private font library. Keep track of the project and editing history.</summary>
    public static Task<PreparedSubtitleStyle> PrepareAsync(SubtitleStylePreset preset, ProjectDocument project,
        string projectDirectory, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(projectDirectory);
        cancellationToken.ThrowIfCancellationRequested();
        SubtitleStylePresetValidator.Validate(preset);
        ProjectValidator.Validate(project);
        return Task.FromResult(new PreparedSubtitleStyle(project, preset.Style, preset.Name, preset.Id));
    }
}
