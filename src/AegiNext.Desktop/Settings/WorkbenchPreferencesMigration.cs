using System.Collections.Immutable;
using System.Text.Json;
using AegiNext.Desktop.Settings.Koumori;
using AegiNext.Desktop.Shortcuts;

namespace AegiNext.Desktop.Settings;

internal static class WorkbenchPreferencesMigration
{
    internal static WorkbenchPreferences Upgrade(WorkbenchPreferences value, ReadOnlySpan<byte> source) =>
        Upgrade(value, source, false, out _);

    internal static WorkbenchPreferences Upgrade(WorkbenchPreferences value, ReadOnlySpan<byte> source,
        bool systemIsLight, out bool migratedColors)
    {
        using var document = JsonDocument.Parse(source.ToArray());
        var root = document.RootElement;
        var appearance = value with
        {
            LightPalette = UpgradePalette(root, nameof(WorkbenchPreferences.LightPalette), value.LightPalette, InterfacePalette.Light),
            DarkPalette = UpgradePalette(root, nameof(WorkbenchPreferences.DarkPalette), value.DarkPalette, InterfacePalette.Dark),
            SubtitleListHideTimes = root.TryGetProperty(nameof(WorkbenchPreferences.SubtitleListHideTimes), out _) && value.SubtitleListHideTimes,
            SubtitleListHideDuration = root.TryGetProperty(nameof(WorkbenchPreferences.SubtitleListHideDuration), out _) && value.SubtitleListHideDuration
        };
        if (appearance.LightPalette != value.LightPalette || appearance.DarkPalette != value.DarkPalette ||
            appearance.SubtitleListHideTimes != value.SubtitleListHideTimes || appearance.SubtitleListHideDuration != value.SubtitleListHideDuration)
        {
            value = appearance;
        }
        var hasLightScheme = root.TryGetProperty(nameof(WorkbenchPreferences.LightAccentColor), out _);
        if (hasLightScheme != root.TryGetProperty(nameof(WorkbenchPreferences.LightAudioGraph), out _) ||
            hasLightScheme != root.TryGetProperty(nameof(WorkbenchPreferences.LightTimelineClips), out _) ||
            hasLightScheme != root.TryGetProperty(nameof(WorkbenchPreferences.LightTimelineGrid), out _))
        {
            throw new InvalidDataException("The light color scheme is incomplete.");
        }

        migratedColors = !hasLightScheme && (root.TryGetProperty(nameof(WorkbenchPreferences.AccentColor), out _) ||
            root.TryGetProperty(nameof(WorkbenchPreferences.AudioGraph), out _) ||
            root.TryGetProperty(nameof(WorkbenchPreferences.TimelineClips), out _) ||
            root.TryGetProperty(nameof(WorkbenchPreferences.TimelineGrid), out _));
        if (migratedColors && (value.Theme == WorkbenchTheme.LIGHT || value.Theme == WorkbenchTheme.SYSTEM && systemIsLight) &&
            value.AudioGraph is not null && value.TimelineClips is not null)
        {
            value = value with
            {
                LightAccentColor = value.AccentColor,
                LightAudioGraph = AudioGraphPalettes.Resolve(value.AudioGraph, true),
                LightTimelineClips = TimelineClipPalettes.Resolve(value.TimelineClips, true),
                LightTimelineGrid = value.TimelineGrid,
                AccentColor = WorkbenchPreferences.DEFAULT_ACCENT_COLOR,
                AudioGraph = new(),
                TimelineClips = new(),
                TimelineGrid = new()
            };
        }

        if (document.RootElement.TryGetProperty(nameof(WorkbenchPreferences.Koumori), out var koumori) &&
            koumori.ValueKind == JsonValueKind.Object &&
            !koumori.TryGetProperty(nameof(KoumoriPreferences.ModelSource), out _) &&
            value.Koumori is { } preferences && preferences.ModelSource != KoumoriModelSource.MANUAL &&
            !string.IsNullOrWhiteSpace(preferences.ModelDirectory))
        {
            value = value with { Koumori = preferences with { ModelSource = KoumoriModelSource.MANUAL } };
        }

        return Upgrade(value);
    }

    private static InterfacePalette UpgradePalette(JsonElement root, string key, InterfacePalette palette, InterfacePalette defaults)
    {
        return root.TryGetProperty(key, out var saved) && saved.ValueKind == JsonValueKind.Object &&
               !saved.TryGetProperty(nameof(InterfacePalette.SectionBackground), out _)
            ? palette with { SectionBackground = defaults.SectionBackground }
            : palette;
    }

    internal static WorkbenchPreferences Upgrade(WorkbenchPreferences value)
    {
        if (value.Version != 1 || value.ShortcutBindings.IsDefault)
        {
            return value;
        }

        ShortcutConfiguration.Validate(value.ShortcutBindings);
        var present = value.ShortcutBindings.Select(binding => binding.Command).ToHashSet();
        var commands = Enum.GetValues<WorkbenchCommand>();
        var legacy = commands.Where(command => command <= WorkbenchCommand.VIEW_TIMELINE);
        var previous = commands.Where(command => command <= WorkbenchCommand.LAYOUT_RESTORE_DEFAULT);
        var current = commands.Where(command => command <= WorkbenchCommand.VIEW_LOG);
        var subtitleDetails = commands.Where(command => command <= WorkbenchCommand.OPEN_SUBTITLE_DETAILS);
        var focusCommands = commands.Where(command => command <= WorkbenchCommand.END_TEXT_INPUT);
        var projectCommands = commands.Where(command => command <= WorkbenchCommand.CLOSE_PROJECT);
        var aboutCommands = commands.Where(command => command <= WorkbenchCommand.OPEN_ABOUT);
        var maskCommands = commands.Where(command => command <= WorkbenchCommand.VIEW_MASKS);
        var clipCommands = commands.Where(command => command <= WorkbenchCommand.PASTE_CLIPS);
        var timingCommands = commands.Where(command => command <= WorkbenchCommand.INSERT_SUBTITLE_LINE_BREAK);
        var processorCommands = commands.Where(command => command <= WorkbenchCommand.APPLY_TIMING_POST_PROCESSOR);
        var mergeCommands = commands.Where(command => command <= WorkbenchCommand.MERGE_PROJECT);
        var clipBoundaryCommands = commands.Where(command => command <= WorkbenchCommand.SEEK_CLIP_END);
        var updateCommands = commands.Where(command => command <= WorkbenchCommand.CHECK_UPDATES);
        var imageCommands = commands.Where(command => command <= WorkbenchCommand.IMPORT_IMAGES);
        var drawingCommands = commands.Where(command => command <= WorkbenchCommand.VIEW_DRAWING_TOOLS);
        var effectLibraryCommands = commands.Where(command => command <= WorkbenchCommand.OPEN_EFFECT_LIBRARY_TRANSFER);
        var autoTimingCommands = commands.Where(command => command <= WorkbenchCommand.AUTO_TIMING);
        var lrcCommands = commands.Where(command => command <= WorkbenchCommand.EXPORT_ENHANCED_LRC);
        var openAudioCommands = commands.Where(command => command <= WorkbenchCommand.OPEN_AUDIO);
        var auditionEndCommands = commands.Where(command => command <= WorkbenchCommand.AUDITION_SUBTITLE_END);
        var frameCommands = commands.Where(command => command <= WorkbenchCommand.NEXT_FRAME);
        var videoInfoCommands = commands.Where(command => command <= WorkbenchCommand.VIEW_VIDEO_INFO);
        var holdPreviewCommands = commands.Where(command => command <= WorkbenchCommand.HOLD_SUBTITLE_PREVIEW);
        var preserveFrameBindings = present.SetEquals(frameCommands) || present.SetEquals(videoInfoCommands) ||
                                    present.SetEquals(holdPreviewCommands) ||
                                    present.SetEquals(commands.Where(command => command <= WorkbenchCommand.OPEN_VOICE_LIBRARY)) ||
                                    present.SetEquals(commands.Where(command => command <= WorkbenchCommand.OPEN_EXPORT_PRESET_LIBRARY));
        if (!preserveFrameBindings && !present.SetEquals(auditionEndCommands) && !present.SetEquals(openAudioCommands) && !present.SetEquals(lrcCommands) && !present.SetEquals(autoTimingCommands) && !present.SetEquals(effectLibraryCommands) && !present.SetEquals(drawingCommands) && !present.SetEquals(imageCommands) && !present.SetEquals(updateCommands) && !present.SetEquals(clipBoundaryCommands) && !present.SetEquals(mergeCommands) && !present.SetEquals(processorCommands) && !present.SetEquals(timingCommands) && !present.SetEquals(clipCommands) && !present.SetEquals(maskCommands) && !present.SetEquals(aboutCommands) && !present.SetEquals(legacy) && !present.SetEquals(previous) && !present.SetEquals(current) && !present.SetEquals(subtitleDetails) && !present.SetEquals(focusCommands) && !present.SetEquals(projectCommands))
        {
            return value;
        }

        var existing = preserveFrameBindings ? value.ShortcutBindings : value.ShortcutBindings.Select(binding => binding.Command switch
        {
            WorkbenchCommand.SEEK_BACKWARD when ShortcutConfiguration.NormalizeGesture(binding.Gesture) == "Left" =>
                binding with { Gesture = string.Empty },
            WorkbenchCommand.SEEK_FORWARD when ShortcutConfiguration.NormalizeGesture(binding.Gesture) == "Right" =>
                binding with { Gesture = string.Empty },
            _ => binding
        }).ToImmutableArray();
        var occupied = existing.Select(binding => ShortcutConfiguration.ParseBinding(binding.Gesture, OperatingSystem.IsMacOS()))
            .OfType<ShortcutGesture>().ToHashSet();
        var additions = ShortcutDefaults.CreateBindings().Where(binding => !present.Contains(binding.Command))
            .Select(binding =>
            {
                return ShortcutConfiguration.ParseBinding(binding.Gesture, OperatingSystem.IsMacOS()) is { } gesture &&
                       !occupied.Add(gesture)
                    ? binding with { Gesture = string.Empty }
                    : binding;
            });
        return value with { ShortcutBindings = existing.AddRange(additions) };
    }
}
