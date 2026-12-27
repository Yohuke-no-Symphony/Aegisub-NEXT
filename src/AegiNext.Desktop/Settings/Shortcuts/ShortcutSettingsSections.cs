using AegiNext.Desktop.Shortcuts;

namespace AegiNext.Desktop.Settings.Shortcuts;

/// <summary>The function division and display order of shortcut keys remain unchanged; the command routing or configuration storage does not change either.</summary>
internal static class ShortcutSettingsSections
{
    internal static ShortcutSettingsListItem[] CreateItems(IEnumerable<ShortcutSettingRow> rows)
    {
        var remaining = rows.ToDictionary(row => row.Command);
        var items = new List<ShortcutSettingsListItem>();
        AddSection("Settings.ShortcutSectionProjectFiles",
        [
            WorkbenchCommand.NEW_PROJECT, WorkbenchCommand.OPEN_PROJECT, WorkbenchCommand.MERGE_PROJECT,
            WorkbenchCommand.CLOSE_PROJECT,
            WorkbenchCommand.SAVE_PROJECT, WorkbenchCommand.SAVE_PROJECT_AS, WorkbenchCommand.OPEN_MEDIA, WorkbenchCommand.OPEN_AUDIO,
            WorkbenchCommand.IMPORT_SUBTITLES, WorkbenchCommand.IMPORT_ASS, WorkbenchCommand.IMPORT_LRC, WorkbenchCommand.IMPORT_IMAGES,
            WorkbenchCommand.EXPORT_SUBTITLES, WorkbenchCommand.EXPORT_ASS, WorkbenchCommand.EXPORT_LRC, WorkbenchCommand.EXPORT_ENHANCED_LRC, WorkbenchCommand.EXPORT_VIDEO
        ]);
        AddSection("Settings.ShortcutSectionEditing",
        [
            WorkbenchCommand.UNDO, WorkbenchCommand.REDO, WorkbenchCommand.COPY_CLIPS,
            WorkbenchCommand.PASTE_CLIPS, WorkbenchCommand.END_TEXT_INPUT
        ]);
        AddSection("Settings.ShortcutSectionSubtitlesTiming",
        [
            WorkbenchCommand.ADD_SUBTITLE, WorkbenchCommand.DELETE_SUBTITLE, WorkbenchCommand.SPLIT_SUBTITLE,
            WorkbenchCommand.MERGE_SUBTITLE, WorkbenchCommand.OPEN_SUBTITLE_DETAILS,
            WorkbenchCommand.ADVANCE_SUBTITLE_ROW, WorkbenchCommand.INSERT_SUBTITLE_LINE_BREAK,
            WorkbenchCommand.TIMING_ENTER, WorkbenchCommand.TIMING_EXIT, WorkbenchCommand.APPLY_TIMING_POST_PROCESSOR
        ]);
        AddSection("Settings.ShortcutSectionPlaybackAudition",
        [
            WorkbenchCommand.PLAY_PAUSE, WorkbenchCommand.PREVIOUS_FRAME, WorkbenchCommand.NEXT_FRAME,
            WorkbenchCommand.SEEK_BACKWARD, WorkbenchCommand.SEEK_FORWARD,
            WorkbenchCommand.SEEK_CLIP_START, WorkbenchCommand.SEEK_CLIP_END,
            WorkbenchCommand.AUDITION_BEFORE_SUBTITLE, WorkbenchCommand.AUDITION_AFTER_SUBTITLE,
            WorkbenchCommand.AUDITION_SUBTITLE_BEGIN, WorkbenchCommand.AUDITION_SUBTITLE_END, WorkbenchCommand.AUDITION_SUBTITLE,
            WorkbenchCommand.HOLD_SUBTITLE_PREVIEW
        ]);
        AddSection("Settings.ShortcutSectionPanelViews",
        [
            WorkbenchCommand.VIEW_SUBTITLES, WorkbenchCommand.VIEW_TIMELINE, WorkbenchCommand.VIEW_PREVIEW, WorkbenchCommand.VIEW_VIDEO_INFO,
            WorkbenchCommand.VIEW_ASSETS, WorkbenchCommand.VIEW_DRAWING_TOOLS, WorkbenchCommand.VIEW_STYLES, WorkbenchCommand.VIEW_EFFECTS,
            WorkbenchCommand.VIEW_EFFECT_PRESETS, WorkbenchCommand.VIEW_MASKS,
            WorkbenchCommand.AUTO_TIMING, WorkbenchCommand.VIEW_EXPORT, WorkbenchCommand.VIEW_LOG
        ]);
        AddSection("Settings.ShortcutSectionLayouts",
        [
            WorkbenchCommand.LAYOUT_SAVE, WorkbenchCommand.LAYOUT_SAVE_AS,
            WorkbenchCommand.LAYOUT_MANAGE, WorkbenchCommand.LAYOUT_RESTORE_DEFAULT
        ]);
        AddSection("Settings.ShortcutSectionApplication",
        [
            WorkbenchCommand.OPEN_SETTINGS, WorkbenchCommand.OPEN_EFFECT_DESIGNER, WorkbenchCommand.OPEN_STYLE_LIBRARY, WorkbenchCommand.OPEN_EFFECT_SCRIPT_LIBRARY,
            WorkbenchCommand.OPEN_VOICE_LIBRARY, WorkbenchCommand.OPEN_EXPORT_PRESET_LIBRARY, WorkbenchCommand.OPEN_EFFECT_LIBRARY_TRANSFER,
            WorkbenchCommand.CHECK_UPDATES, WorkbenchCommand.OPEN_ABOUT, WorkbenchCommand.EXIT
        ]);
        if (remaining.Count != 0)
        {
            throw new InvalidOperationException("Some shortcut commands are missing from the settings sections.");
        }

        return items.ToArray();

        void AddSection(string titleKey, WorkbenchCommand[] commands)
        {
            items.Add(new(titleKey));
            foreach (var command in commands)
            {
                if (!remaining.Remove(command, out var row))
                {
                    throw new InvalidOperationException($"A command is missing from the shortcut sections or appears more than once: {command}.");
                }

                items.Add(new(row));
            }
        }
    }
}
