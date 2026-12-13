using System.Text.Json;
using AegiNext.Application.Presets;
using AegiNext.Core.Projects;
using AegiNext.Desktop.Controllers;
using AegiNext.Desktop.Workspace;
using AegiNext.Export;
using AegiNext.Mcp.Protocol;
using AegiNext.SubtitleFormats;

namespace AegiNext.Desktop.Automation;

internal sealed partial class McpProjectTools
{
    private static McpProjectTool[] WorkflowTools() =>
    [
        Read("get_project_details", "Read the selected project's canvas, media binding, mediaDurationUs upper bound when ready, and preview status.", GetProjectDetails),
        WriteAsync("bind_media", "Open a local media source and replace the project's current video/audio binding. Returns mediaDurationUs when ready.", BindMediaAsync, false,
            Required("path", NONEMPTY_TEXT)),
        WriteAsync("set_preview_playback", "Play or pause the selected project's preview.", SetPreviewPlaybackAsync, false,
            Required("playing", FLAG)),
        WriteAsync("seek_preview", "Seek the open project preview to an exact project time.", SeekPreviewAsync, false, Required("time", TIME)),
        WriteAsync("audition_audio", "Audition the bound audio in a project-time interval or over the specified subtitle.", AuditionAsync, false,
            Optional("subtitleId", ID), Optional("start", TIME), Optional("end", TIME)),
        WriteAsync("merge_projects", "Merge the specified saved AegiNext projects into the target project with their supported resources.", MergeProjectsAsync, false,
            Required("paths", PATHS)),
        WriteAsync("import_subtitles", "Import subtitles as new track content. Set acceptConversionLosses only after reviewing conversion diagnostics.", ImportSubtitlesAsync, false,
            Required("path", NONEMPTY_TEXT), Required("format", Choices("ass", "srt", "lrc", "enhanced_lrc")),
            Optional("acceptConversionLosses", FLAG), Optional("stylePresetId", ID)),
        WriteAsync("export_subtitles", "Export a subtitle file from the current project snapshot to a new path.", ExportSubtitlesAsync, false,
            Required("path", NONEMPTY_TEXT), Required("format", Choices("ass", "srt", "lrc", "enhanced_lrc")),
            Optional("acceptConversionLosses", FLAG)),
        WriteAsync("export_video", "Export an independent rendered project video snapshot to a new output path.", ExportVideoAsync, false,
            Required("path", NONEMPTY_TEXT), Optional<VideoExportSettings>("settings")),
        WriteAsync("export_audio", "Export the complete bound audio stream to a new output path.", ExportAudioAsync, false,
            Required("path", NONEMPTY_TEXT), Optional<AudioFileFormat>("format"), Optional("bitrate", INDEX)),
        WriteAsync("mux_subtitles", "Copy the bound source audio/video and append editable subtitle text. Set acceptConversionLosses when formatting diagnostics are acceptable.", MuxSubtitlesAsync, false,
            Required("path", NONEMPTY_TEXT), Optional("acceptConversionLosses", FLAG)),
        ReadAsync("inspect_effect_library_import", "Read an effect-library import preview for ASS, .aegistyles, .aegieffect, .aegifx and .aegilibrary files.", InspectLibraryImportAsync,
            Required("paths", PATHS)),
        WriteAsync("import_effect_library", "Import style and effect files. By default imports new entries and skips conflicts. Set replaceConflicts to replace uniquely matching existing entries.", ImportLibraryAsync, false,
            Required("paths", PATHS), Required("expectedLibraryRevision", ID), Optional("replaceConflicts", FLAG)),
        WriteAsync("export_effect_library", "Export the personal library as a package, one style preset, one complete effect preset, or one effect script.", ExportLibraryAsync, false,
            Required("path", NONEMPTY_TEXT), Required("format", Choices("package", "style", "effect", "script")),
            Optional("presetId", ID), Optional("includeFonts", FLAG))
    ];

    private static McpToolResult GetProjectDetails(WorkbenchSession session, JsonElement arguments)
    {
        var document = session.DocumentSnapshot;
        var preview = session.Controller.Snapshot;
        return Result(new
        {
            name = session.ProjectDisplayName, path = session.ProjectPath,
            canvas = new { document.Width, document.Height, document.FrameRate, document.ReferenceWhiteNits },
            document.Media, mediaDurationUs = MediaDurationUs(session, preview), session.CurrentTrackId, revision = session.TaskInputRevision,
            preview = new { preview.State, preview.Duration, preview.AudioAvailable, position = session.ProjectPosition }
        });
    }

    private static long? MediaDurationUs(WorkbenchSession session, VideoPreviewSnapshot preview) =>
        session.GetMcpMediaDuration(preview) is { } duration ? McpProjectTimeConverter.MediaDurationUs(duration) : null;

    private static async Task<McpToolResult> SetPreviewPlaybackAsync(WorkbenchSession session, JsonElement arguments,
        CancellationToken cancellationToken)
    {
        var playing = Boolean(arguments, "playing");
        await session.SetMcpPlaybackAsync(playing, cancellationToken);
        return Result(new { state = session.Controller.Snapshot.State, position = session.ProjectPosition });
    }

    private static async Task<McpToolResult> BindMediaAsync(WorkbenchSession session, JsonElement arguments, CancellationToken cancellationToken)
    {
        var path = ProjectAssetLocation.ResolveInputPath(String(arguments, "path"), session.ProjectDirectory);
        await session.BindMcpMediaAsync(path, cancellationToken);
        return Result(new { path, binding = session.DocumentSnapshot.Media, mediaDurationUs = MediaDurationUs(session, session.Controller.Snapshot) });
    }

    private static async Task<McpToolResult> SeekPreviewAsync(WorkbenchSession session, JsonElement arguments, CancellationToken cancellationToken)
    {
        var time = Time(arguments, "time");
        await session.SeekMcpPreviewAsync(time, cancellationToken);
        return Result(new { position = session.ProjectPosition });
    }

    private static async Task<McpToolResult> AuditionAsync(WorkbenchSession session, JsonElement arguments, CancellationToken cancellationToken)
    {
        var id = OptionalGuid(arguments, "subtitleId");
        if (id.HasValue && (arguments.TryGetProperty("start", out _) || arguments.TryGetProperty("end", out _)))
        {
            throw Invalid("Provide subtitleId, or start and end.");
        }
        var line = id is { } subtitleId ? FindSubtitle(session, subtitleId) : null;
        var start = line?.Start ?? Time(arguments, "start");
        var end = line?.End ?? Time(arguments, "end");
        await session.AuditionMcpRangeAsync(start, end, cancellationToken);
        return Result(new { start, end });
    }

    private static async Task<McpToolResult> MergeProjectsAsync(WorkbenchSession session, JsonElement arguments, CancellationToken cancellationToken)
    {
        var paths = PathArray(arguments, "paths").Select(path => Path.GetFullPath(path, session.ProjectDirectory)).ToArray();
        var result = await session.MergeMcpProjectsAsync(paths, cancellationToken);
        return Result(new { result.ImportedTrackIds, result.ImportedSubtitleIds, result.ImportedLayerIds });
    }

    private static async Task<McpToolResult> ImportSubtitlesAsync(WorkbenchSession session, JsonElement arguments, CancellationToken cancellationToken)
    {
        var path = Path.GetFullPath(String(arguments, "path"), session.ProjectDirectory);
        var format = ReadSubtitleFormat(arguments, path);
        var presetId = OptionalGuid(arguments, "stylePresetId");
        if (presetId.HasValue && (format == SubtitleExchangeFormat.ASS ||
            !session.StyleLibrary.Snapshot.Presets.Any(preset => preset.Id == presetId)))
        {
            throw Invalid("Provide an existing stylePresetId when importing SRT or LRC.");
        }
        var source = session.DocumentSnapshot;
        var conversion = new McpSubtitleConversion(Boolean(arguments, "acceptConversionLosses"));
        await session.ImportMcpSubtitlesAsync(path, format, null, presetId, conversion, cancellationToken);
        var imported = session.DocumentSnapshot;
        return Result(new
        {
            path, conversion.Diagnostics,
            subtitleIds = imported.Subtitles.Select(line => line.Id).Except(source.Subtitles.Select(line => line.Id)).ToArray(),
            trackIds = imported.Tracks.Select(track => track.Id).Except(source.Tracks.Select(track => track.Id)).ToArray(),
            clipIds = imported.Layers.Select(clip => clip.Id).Except(source.Layers.Select(clip => clip.Id)).ToArray()
        });
    }

    private static async Task<McpToolResult> ExportSubtitlesAsync(WorkbenchSession session, JsonElement arguments, CancellationToken cancellationToken)
    {
        var path = NewOutputPath(session, arguments);
        var format = ReadSubtitleFormat(arguments, path);
        var conversion = new McpSubtitleConversion(Boolean(arguments, "acceptConversionLosses"));
        await session.ExportMcpSubtitlesAsync(path, format, conversion, cancellationToken);
        return Result(new { path, conversion.Diagnostics });
    }

    private static SubtitleExchangeFormat ReadSubtitleFormat(JsonElement arguments, string path)
    {
        var format = EnumArgument<SubtitleExchangeFormat>(arguments, "format");
        var extension = format switch
        {
            SubtitleExchangeFormat.ASS => ".ass",
            SubtitleExchangeFormat.SRT => ".srt",
            _ => ".lrc"
        };
        return string.Equals(extension, Path.GetExtension(path), StringComparison.OrdinalIgnoreCase)
            ? format : throw Invalid($"The path must end in '{extension}'.");
    }

    private static async Task<McpToolResult> ExportVideoAsync(WorkbenchSession session, JsonElement arguments, CancellationToken cancellationToken)
    {
        var output = NewOutputPath(session, arguments);
        var settings = arguments.TryGetProperty("settings", out _) ? Object<VideoExportSettings>(arguments, "settings") : new();
        if (settings.Container != VideoContainerFormat.AUTO &&
            VideoExportCapabilities.GetContainer(Path.GetExtension(output)) != settings.Container)
        {
            throw Invalid("The path extension must match the requested video container.");
        }
        var request = new VideoExportRequest(session.DocumentSnapshot, session.ProjectDirectory, output)
        {
            FontFamilies = session.ApplicationContext.EffectLibrary.Snapshot.FontFamilies
        }.WithSettings(settings);
        return Result(await session.ExportMcpVideoAsync(request, cancellationToken));
    }

    private static async Task<McpToolResult> ExportAudioAsync(WorkbenchSession session, JsonElement arguments, CancellationToken cancellationToken)
    {
        var output = NewOutputPath(session, arguments);
        var format = arguments.TryGetProperty("format", out _) ? EnumArgument<AudioFileFormat>(arguments, "format") : AudioFileFormat.Copy;
        var request = new AudioExportRequest(session.DocumentSnapshot, session.ProjectDirectory, output)
        {
            Format = format,
            Bitrate = arguments.TryGetProperty("bitrate", out _) ? Integer(arguments, "bitrate", 1) : 192000
        };
        return Result(await session.ExportMcpAudioAsync(request, cancellationToken));
    }

    private static async Task<McpToolResult> MuxSubtitlesAsync(WorkbenchSession session, JsonElement arguments, CancellationToken cancellationToken)
    {
        var output = NewOutputPath(session, arguments);
        var document = session.DocumentSnapshot;
        var diagnostics = await Task.Run(() => SubtitleFormatLossAnalysis.ForSrt(document), cancellationToken);
        if (!diagnostics.IsEmpty && !Boolean(arguments, "acceptConversionLosses"))
        {
            throw new McpOperationException("conversion_confirmation_required", string.Join("\n", diagnostics.Select(value => value.Message)));
        }
        var result = await session.ExportMcpSubtitleMuxAsync(new(document, session.ProjectDirectory, output), cancellationToken);
        return Result(new { result, diagnostics });
    }

    private static async Task<McpToolResult> InspectLibraryImportAsync(WorkbenchSession session, JsonElement arguments,
        CancellationToken cancellationToken)
    {
        var paths = PathArray(arguments, "paths").Select(path => Path.GetFullPath(path, session.ProjectDirectory)).ToArray();
        var plan = await session.ApplicationContext.AnalyzeEffectLibraryImportAsync(paths, cancellationToken);
        return Result(new { libraryRevision = plan.ExpectedRevision, rows = plan.Rows });
    }

    private static async Task<McpToolResult> ImportLibraryAsync(WorkbenchSession session, JsonElement arguments,
        CancellationToken cancellationToken)
    {
        var source = session.DocumentSnapshot;
        var inputRevision = session.TaskInputRevision;
        var context = session.ApplicationContext;
        var paths = PathArray(arguments, "paths").Select(path => Path.GetFullPath(path, session.ProjectDirectory)).ToArray();
        var revision = ReadLibraryRevision(arguments);
        var replace = Boolean(arguments, "replaceConflicts");
        var plan = await context.AnalyzeEffectLibraryImportAsync(paths, cancellationToken);
        if (plan.ExpectedRevision != revision)
        {
            throw LibraryChanged();
        }
        EnsureProjectInputCurrent(session, source, inputRevision);
        var decisions = plan.Rows.ToDictionary(row => row.Index, row => row.ConflictGroupId.HasValue
            ? EffectLibraryImportDecision.SKIP
            : replace && row.CanReplace ? EffectLibraryImportDecision.REPLACE
            : row.CanImport ? EffectLibraryImportDecision.IMPORT : EffectLibraryImportDecision.SKIP);
        try
        {
            await context.RunEffectLibraryOperationAsync(() => context.EffectLibraryTransfer.CommitImportAsync(
                plan, decisions, cancellationToken: cancellationToken), reportError: false);
        }
        catch (InvalidOperationException) when (context.EffectLibrary.Snapshot.Revision != revision)
        {
            throw LibraryChanged();
        }
        return Result(new
        {
            libraryRevision = context.EffectLibrary.Snapshot.Revision,
            rows = plan.Rows.Select(row => new { row.Name, row.Kind, row.SourceName, row.Diagnostics, decision = decisions[row.Index] })
        });
    }

    private static async Task<McpToolResult> ExportLibraryAsync(WorkbenchSession session, JsonElement arguments,
        CancellationToken cancellationToken)
    {
        var path = NewOutputPath(session, arguments);
        var format = String(arguments, "format");
        var id = OptionalGuid(arguments, "presetId");
        var includeFonts = Boolean(arguments, "includeFonts", true);
        var extension = format switch
        {
            "package" => ".aegilibrary",
            "style" => ".aegistyles",
            "effect" => ".aegieffect",
            "script" => ".aegifx",
            _ => throw Invalid("Unknown effect library export format.")
        };
        if (!string.Equals(extension, Path.GetExtension(path), StringComparison.OrdinalIgnoreCase))
        {
            throw Invalid($"The export path must end in '{extension}'.");
        }
        if (format == "package" ? id.HasValue : !id.HasValue)
        {
            throw Invalid("Supply presetId for a single preset or omit it to export a library package.");
        }
        var library = await RefreshLibraryAsync(session, cancellationToken);
        var service = session.ApplicationContext.EffectLibraryTransfer;
        if (format == "package")
        {
            await service.ExportAllPackageAsync(library, path, cancellationToken: cancellationToken, includeFonts: includeFonts);
        }
        else if (format == "style")
        {
            var preset = library.Styles.Presets.FirstOrDefault(preset => preset.Id == id) ?? throw Missing("Style preset", id!.Value);
            await service.ExportStyleAsync(preset, path, cancellationToken: cancellationToken, includeFonts: includeFonts);
        }
        else
        {
            var effect = library.Effects.Presets.FirstOrDefault(preset => preset.Id == id) ?? throw Missing("Effect preset", id!.Value);
            await (format == "script" ? service.ExportEffectSourceAsync(effect, path, cancellationToken: cancellationToken)
                : service.ExportEffectAsync(effect, path, cancellationToken: cancellationToken));
        }
        return Result(new { path, libraryRevision = library.Revision });
    }

    private static string NewOutputPath(WorkbenchSession session, JsonElement arguments)
    {
        var path = Path.GetFullPath(String(arguments, "path"), session.ProjectDirectory);
        session.ApplicationContext.LibraryPaths.RequireExternalExportPath(path);
        if (File.Exists(path) || Directory.Exists(path))
        {
            throw new McpOperationException("output_exists", "Choose a new output path.");
        }
        return path;
    }
}
