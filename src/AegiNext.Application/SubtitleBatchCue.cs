using AegiNext.Core.Timing;

namespace AegiNext.Application;

/// <summary>The subtitle lines to be created, along with optional project color markers. New markers can be imported when the name and color values are specified.</summary>
public sealed record SubtitleBatchCue(MediaTime Start, MediaTime End, string Text, Guid? ColorTagId = null,
    string? ColorTagName = null, string? ColorHex = null);
