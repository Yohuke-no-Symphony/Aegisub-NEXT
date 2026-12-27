using System.Collections.Immutable;
using Avalonia.Input;

namespace AegiNext.Desktop.Shortcuts;

/// <summary>The default shortcut keys are portable and do not require registration with the operating system's global shortcuts.</summary>
public static class ShortcutDefaults
{
    /// <summary>Returns the default binding for all commands; restoring the default setting does not modify the caller's old array.</summary>
    public static ImmutableArray<ShortcutBinding> CreateBindings()
    {
        return
        [
            new(WorkbenchCommand.NEW_PROJECT, "CmdOrCtrl+N"),
            new(WorkbenchCommand.OPEN_PROJECT, "CmdOrCtrl+O"),
            new(WorkbenchCommand.SAVE_PROJECT, "CmdOrCtrl+S"),
            new(WorkbenchCommand.SAVE_PROJECT_AS, "CmdOrCtrl+Shift+S"),
            new(WorkbenchCommand.OPEN_MEDIA, "CmdOrCtrl+Shift+O"),
            new(WorkbenchCommand.IMPORT_SUBTITLES, "CmdOrCtrl+I"),
            new(WorkbenchCommand.EXPORT_SUBTITLES, "CmdOrCtrl+Shift+E"),
            new(WorkbenchCommand.UNDO, "CmdOrCtrl+Z"),
            new(WorkbenchCommand.REDO, "CmdOrCtrl+Shift+Z"),
            new(WorkbenchCommand.OPEN_SETTINGS, "CmdOrCtrl+OemComma"),
            new(WorkbenchCommand.PLAY_PAUSE, "Space"),
            new(WorkbenchCommand.SEEK_BACKWARD, ""),
            new(WorkbenchCommand.SEEK_FORWARD, ""),
            new(WorkbenchCommand.TIMING_ENTER, "F8"),
            new(WorkbenchCommand.TIMING_EXIT, "F9"),
            new(WorkbenchCommand.ADD_SUBTITLE, "CmdOrCtrl+Enter"),
            new(WorkbenchCommand.DELETE_SUBTITLE, "Delete"),
            new(WorkbenchCommand.SPLIT_SUBTITLE, "CmdOrCtrl+Shift+D"),
            new(WorkbenchCommand.MERGE_SUBTITLE, "CmdOrCtrl+Shift+M"),
            new(WorkbenchCommand.EXPORT_VIDEO, "CmdOrCtrl+E"),
            new(WorkbenchCommand.EXIT, ""),
            new(WorkbenchCommand.VIEW_STYLES, ""),
            new(WorkbenchCommand.VIEW_EFFECTS, ""),
            new(WorkbenchCommand.VIEW_EXPORT, ""),
            new(WorkbenchCommand.VIEW_TIMELINE, ""),
            new(WorkbenchCommand.VIEW_PREVIEW, ""),
            new(WorkbenchCommand.VIEW_SUBTITLES, ""),
            new(WorkbenchCommand.LAYOUT_SAVE, ""),
            new(WorkbenchCommand.LAYOUT_SAVE_AS, ""),
            new(WorkbenchCommand.LAYOUT_MANAGE, ""),
            new(WorkbenchCommand.LAYOUT_RESTORE_DEFAULT, ""),
            new(WorkbenchCommand.VIEW_LOG, ""),
            new(WorkbenchCommand.IMPORT_ASS, ""),
            new(WorkbenchCommand.EXPORT_ASS, ""),
            new(WorkbenchCommand.OPEN_SUBTITLE_DETAILS, ""),
            new(WorkbenchCommand.END_TEXT_INPUT, "Escape"),
            new(WorkbenchCommand.CLOSE_PROJECT, ""),
            new(WorkbenchCommand.OPEN_ABOUT, ""),
            new(WorkbenchCommand.VIEW_MASKS, ""),
            new(WorkbenchCommand.COPY_CLIPS, "CmdOrCtrl+C"),
            new(WorkbenchCommand.PASTE_CLIPS, "CmdOrCtrl+V"),
            new(WorkbenchCommand.AUDITION_BEFORE_SUBTITLE, "Q"),
            new(WorkbenchCommand.AUDITION_AFTER_SUBTITLE, "W"),
            new(WorkbenchCommand.AUDITION_SUBTITLE_BEGIN, "E"),
            new(WorkbenchCommand.AUDITION_SUBTITLE, "R"),
            new(WorkbenchCommand.ADVANCE_SUBTITLE_ROW, "Enter"),
            new(WorkbenchCommand.INSERT_SUBTITLE_LINE_BREAK, "Shift+Enter"),
            new(WorkbenchCommand.APPLY_TIMING_POST_PROCESSOR, ""),
            new(WorkbenchCommand.MERGE_PROJECT, ""),
            new(WorkbenchCommand.SEEK_CLIP_START, "Shift+Q"),
            new(WorkbenchCommand.SEEK_CLIP_END, "Shift+W"),
            new(WorkbenchCommand.CHECK_UPDATES, ""),
            new(WorkbenchCommand.VIEW_ASSETS, ""),
            new(WorkbenchCommand.IMPORT_IMAGES, ""),
            new(WorkbenchCommand.VIEW_DRAWING_TOOLS, ""),
            new(WorkbenchCommand.VIEW_EFFECT_PRESETS, ""),
            new(WorkbenchCommand.OPEN_STYLE_LIBRARY, ""),
            new(WorkbenchCommand.OPEN_EFFECT_SCRIPT_LIBRARY, ""),
            new(WorkbenchCommand.OPEN_EFFECT_LIBRARY_TRANSFER, ""),
            new(WorkbenchCommand.AUTO_TIMING, ""),
            new(WorkbenchCommand.IMPORT_LRC, ""),
            new(WorkbenchCommand.EXPORT_LRC, ""),
            new(WorkbenchCommand.EXPORT_ENHANCED_LRC, ""),
            new(WorkbenchCommand.OPEN_AUDIO, ""),
            new(WorkbenchCommand.AUDITION_SUBTITLE_END, ""),
            new(WorkbenchCommand.PREVIOUS_FRAME, "Left"),
            new(WorkbenchCommand.NEXT_FRAME, "Right"),
            new(WorkbenchCommand.VIEW_VIDEO_INFO, ""),
            new(WorkbenchCommand.HOLD_SUBTITLE_PREVIEW, ShortcutModifierPair.Format(KeyModifiers.Shift)),
            new(WorkbenchCommand.OPEN_VOICE_LIBRARY, ""),
            new(WorkbenchCommand.OPEN_EXPORT_PRESET_LIBRARY, ""),
            new(WorkbenchCommand.OPEN_EFFECT_DESIGNER, "")
        ];
    }
}
