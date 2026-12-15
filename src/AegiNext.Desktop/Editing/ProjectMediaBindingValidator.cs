using AegiNext.Core.Projects;
using AegiNext.Core.Timing;
using AegiNext.Desktop.Controllers;
using AegiNext.Desktop.I18n;

namespace AegiNext.Desktop.Editing;

internal static class ProjectMediaBindingValidator
{
    internal static void Validate(ProjectDocument document, VideoPreviewMedia media)
    {
        ArgumentNullException.ThrowIfNull(media);
        ProjectValidator.Validate(document);
        var binding = document.Media ?? throw new InvalidDataException(Localization.Get("Workbench.MediaBindingMissing"));
        if (binding.VideoStreamIndex != media.VideoStreamIndex || binding.AudioStreamIndex != media.AudioStreamIndex)
        {
            throw new InvalidDataException(Localization.Get("Workbench.MediaBindingStreamMismatch"));
        }

        // Use an explicit zero origin when none is reported to preserve the original PTS.
        var origin = media.Start ?? MediaTime.Zero;
        if (binding.MediaOrigin != origin)
        {
            throw new InvalidDataException(Localization.Get("Workbench.MediaBindingOriginMismatch"));
        }

        if (binding.PlaybackOrigin is { } savedPlaybackOrigin && media.PlaybackOrigin is { } probedPlaybackOrigin &&
            savedPlaybackOrigin != probedPlaybackOrigin)
        {
            throw new InvalidDataException(Localization.Get("Workbench.MediaBindingPlaybackOriginMismatch"));
        }

        if (media.IsAudioOnly)
        {
            return;
        }

        if (media.VideoWidth is not > 0 || media.VideoHeight is not > 0 ||
            document.Width != media.VideoWidth || document.Height != media.VideoHeight)
        {
            throw new InvalidDataException(Localization.Get("Workbench.MediaBindingDimensionMismatch"));
        }
    }
}
