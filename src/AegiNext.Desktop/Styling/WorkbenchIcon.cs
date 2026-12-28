using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Material.Icons;
using Material.Icons.Avalonia;
using SkiaSharp;

namespace AegiNext.Desktop.Styling;

internal static class WorkbenchIcon
{
    internal static MaterialIcon Create(string key, double size = 16)
    {
        return new() { Kind = ResolveKind(key), Width = size, Height = size };
    }

    internal static StackPanel Content(string text, string key)
    {
        return new()
        {
            Orientation = Avalonia.Layout.Orientation.Horizontal,
            Spacing = 8,
            HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Center,
            VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center,
            Children =
            {
                Create(key),
                new TextBlock
                    { Text = text, FontSize = 13, VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center }
            }
        };
    }

    internal static Bitmap CreateNative(string key)
    {
        using var bitmap = new SKBitmap(24, 24, SKColorType.Bgra8888, SKAlphaType.Premul);
        using var canvas = new SKCanvas(bitmap);
        canvas.Clear(SKColors.Transparent);
        using var path = SKPath.ParseSvgPathData(MaterialIconDataProvider.GetData(ResolveKind(key)));
        path.FillType = SKPathFillType.EvenOdd;
        using var paint = new SKPaint { Color = new(128, 128, 128), IsAntialias = true };
        canvas.DrawPath(path, paint);
        using var data = bitmap.Encode(SKEncodedImageFormat.Png, 100);
        using var stream = data.AsStream();
        return new(stream);
    }

    internal static MaterialIconKind ResolveKind(string key)
    {
        return key switch
        {
            "New" or "NEW_PROJECT" or "File" => MaterialIconKind.FileDocumentOutline,
            "Open" or "OpenProject" or "OPEN_PROJECT" or "OPEN_MEDIA" => MaterialIconKind.FolderOpen,
            "OPEN_AUDIO" => MaterialIconKind.Waveform,
            "Save" or "SavePreset" or "SAVE_PROJECT" or "LAYOUT_SAVE" => MaterialIconKind.ContentSave,
            "SaveAs" or "SaveEffectAs" or "SAVE_PROJECT_AS" or "LAYOUT_SAVE_AS" => MaterialIconKind.ContentSaveEditOutline,
            "ManageLayouts" or "LAYOUT_MANAGE" => MaterialIconKind.ViewDashboard,
            "RestoreLayout" or "Restore" or "Reset" or "LAYOUT_RESTORE_DEFAULT" => MaterialIconKind.BackupRestore,
            "RestoreCachedTiming" => MaterialIconKind.History,
            "Add" or "AddLayer" or "ADD_SUBTITLE" => MaterialIconKind.Plus,
            "AddTrack" => MaterialIconKind.PlaylistPlus,
            "RenameTrack" => MaterialIconKind.PlaylistEdit,
            "DeleteTrack" => MaterialIconKind.PlaylistRemove,
            "CreateTimelineSubtitle" => MaterialIconKind.Plus,
            "CopyTimelineClips" => MaterialIconKind.ContentCopy,
            "PasteTimelineClips" => MaterialIconKind.ContentPaste,
            "Move" => MaterialIconKind.ArrowAll,
            "ClearClipAnimationTracks" or "ClearEffectClip" => MaterialIconKind.Broom,
            "Delete" or "DeleteKeyframe" or "DELETE_SUBTITLE" or "DeleteTimelineClips" or "EffectInstanceRemove" => MaterialIconKind.Delete,
            "Undo" or "UNDO" or "Edit" => MaterialIconKind.Undo,
            "Redo" or "REDO" => MaterialIconKind.Redo,
            "Import" or "OPEN_EFFECT_LIBRARY_TRANSFER" or "ImportFont" or "IMPORT_SUBTITLES" or "IMPORT_ASS" or "IMPORT_LRC" or "IMPORT_IMAGES" => MaterialIconKind.Import,
            "Download" => MaterialIconKind.Download,
            "Check" => MaterialIconKind.Check,
            "Export" or "ExportText" or "EXPORT_SUBTITLES" or "EXPORT_ASS" or "EXPORT_LRC" or "EXPORT_ENHANCED_LRC" or "EXPORT_VIDEO" or "VIEW_EXPORT" => MaterialIconKind.Export,
            "Settings" or "OPEN_SETTINGS" or "ManageStyles" => MaterialIconKind.Cog,
            "AUTO_TIMING" => MaterialIconKind.Waveform,
            "OPEN_EFFECT_DESIGNER" => MaterialIconKind.PuzzleOutline,
            "OPEN_EXPORT_PRESET_LIBRARY" => MaterialIconKind.Export,
            "OPEN_VOICE_LIBRARY" => MaterialIconKind.AccountVoice,
            "Help" => MaterialIconKind.HelpCircleOutline,
            "OPEN_ABOUT" or "VIEW_VIDEO_INFO" => MaterialIconKind.InformationOutline,
            "HOLD_SUBTITLE_PREVIEW" => MaterialIconKind.Repeat,
            "CHECK_UPDATES" => MaterialIconKind.Update,
            "SubtitleActions" => MaterialIconKind.PlaylistPlay,
            "Play" or "PLAY_PAUSE" or "Playback" or "AUDITION_SUBTITLE" => MaterialIconKind.Play,
            "Pause" => MaterialIconKind.Pause,
            "Loop" => MaterialIconKind.Repeat,
            "LoopOff" => MaterialIconKind.RepeatOff,
            "EnableHighlight" => MaterialIconKind.FormatColorHighlight,
            "HighlightStyle" => MaterialIconKind.FormatText,
            "AppearanceNormal" => MaterialIconKind.CircleOutline,
            "AppearanceInactive" => MaterialIconKind.ClockOutline,
            "AppearanceActive" => MaterialIconKind.CheckCircle,
            "Backward" or "SEEK_BACKWARD" or "AUDITION_BEFORE_SUBTITLE" => MaterialIconKind.Rewind,
            "Forward" or "SEEK_FORWARD" or "AUDITION_AFTER_SUBTITLE" => MaterialIconKind.FastForward,
            "PREVIOUS_FRAME" or "Enter" or "SetStart" or "TIMING_ENTER" or "AUDITION_SUBTITLE_BEGIN" => MaterialIconKind.SkipPrevious,
            "NEXT_FRAME" or "ExitTiming" or "SetEnd" or "TIMING_EXIT" or "AUDITION_SUBTITLE_END" => MaterialIconKind.SkipNext,
            "Split" or "SPLIT_SUBTITLE" => MaterialIconKind.CallSplit,
            "Merge" or "MERGE_SUBTITLE" or "MERGE_PROJECT" => MaterialIconKind.CallMerge,
            "Style" or "Styles" or "OPEN_STYLE_LIBRARY" or "VIEW_STYLES" or "TrackSubtitleStyle" => MaterialIconKind.FormatText,
            "ApplyStyle" or "ApplySelectionPreset" => MaterialIconKind.FormatPaint,
            "TrackStyleAutoApply" => MaterialIconKind.AutoFix,
            "Effects" or "OPEN_EFFECT_SCRIPT_LIBRARY" or "VIEW_EFFECTS" or "ApplyPreset" or "Fade" or "Pop" or "Slide" => MaterialIconKind.Creation,
            "EffectPresets" or "EffectLibrary" or "VIEW_EFFECT_PRESETS" => MaterialIconKind.ViewGridOutline,
            "Subtitles" or "VIEW_SUBTITLES" or "Karaoke" or "ClearKaraoke" => MaterialIconKind.SubtitlesOutline,
            "SubtitleEditor" or "OPEN_SUBTITLE_DETAILS" => MaterialIconKind.TextBoxEditOutline,
            "View" => MaterialIconKind.Eye,
            "ShowTrack" => MaterialIconKind.EyeOutline,
            "HideTrack" => MaterialIconKind.EyeOffOutline,
            "VIEW_PREVIEW" => MaterialIconKind.Monitor,
            "Timeline" or "VIEW_TIMELINE" => MaterialIconKind.Timeline,
            "Magnet" => MaterialIconKind.Magnet,
            "Clock" => MaterialIconKind.ClockOutline,
            "LinkedTiming" => MaterialIconKind.LinkVariant,
            "AddLink" => MaterialIconKind.LinkVariantPlus,
            "RemoveLink" => MaterialIconKind.LinkVariantOff,
            "Refresh" => MaterialIconKind.Refresh,
            "Spectrum" => MaterialIconKind.ChartBar,
            "Waveform" => MaterialIconKind.Waveform,
            "Close" or "Clear" or "EXIT" or "CLOSE_PROJECT" or "Cancel" => MaterialIconKind.Close,
            "Up" or "MoveTrackUp" => MaterialIconKind.ChevronUp,
            "Down" or "MoveTrackDown" => MaterialIconKind.ChevronDown,
            "ExpandTrack" or "ExpandEffectClip" or "ExpandAll" => MaterialIconKind.ArrowExpandVertical,
            "CollapseTrack" or "CollapseEffectClip" or "CollapseAll" => MaterialIconKind.ArrowCollapseVertical,
            "Rectangle" => MaterialIconKind.VectorRectangle,
            "RoundedRectangle" => MaterialIconKind.RoundedCorner,
            "SelectGraphic" => MaterialIconKind.CursorDefault,
            "SelectAll" => MaterialIconKind.CheckboxMultipleMarkedOutline,
            "SelectNone" => MaterialIconKind.CheckboxMultipleBlankOutline,
            "SpatialTransform" => MaterialIconKind.VectorCircle,
            "DrawPath" or "VIEW_DRAWING_TOOLS" => MaterialIconKind.PencilOutline,
            "CropImage" => MaterialIconKind.Crop,
            "EditShapePath" => MaterialIconKind.VectorSquareEdit,
            "DrawArrow" => MaterialIconKind.ArrowRightBoldOutline,
            "SubtitleBackground" => MaterialIconKind.VectorArrangeBelow,
            "StraightSegment" => MaterialIconKind.VectorLine,
            "CurveSegment" => MaterialIconKind.VectorBezier,
            "ClosedPath" => MaterialIconKind.VectorPolygon,
            "FinishPath" => MaterialIconKind.CheckCircle,
            "Ellipse" => MaterialIconKind.VectorCircle,
            "Image" or "VIEW_ASSETS" => MaterialIconKind.Image,
            "EffectBlock.bounce" => MaterialIconKind.ArrowProjectile,
            "EffectBlock.rise" => MaterialIconKind.ArrowUpBoldOutline,
            "EffectBlock.scale" => MaterialIconKind.ArrowExpandAll,
            "EffectBlock.fade" => MaterialIconKind.GradientHorizontal,
            "EffectBlock.rotate" => MaterialIconKind.RotateRightVariant,
            "EffectBlock.move" => MaterialIconKind.Login,
            "EffectBlock.scope" => MaterialIconKind.VectorSelection,
            "EffectBlock.unit" => MaterialIconKind.FormatLetterCase,
            "EffectBlock.stagger" => MaterialIconKind.FormatLetterSpacing,
            "EffectBlock.delay" => MaterialIconKind.TimerSand,
            "EffectBlock.order" => MaterialIconKind.FormatListNumbered,
            "EffectBlock.state" => MaterialIconKind.FormatText,
            "EffectBlock.segment" => MaterialIconKind.MotionPlayOutline,
            "EffectBlock.group" => MaterialIconKind.PuzzleOutline,
            "EffectBlock.if" => MaterialIconKind.SourceBranch,
            "WrapBlocks" => MaterialIconKind.PackageVariantClosed,
            "ChildCanvas" => MaterialIconKind.OpenInNew,
            "ZoomOut" => MaterialIconKind.Minus,
            "EffectBlock.for" => MaterialIconKind.Repeat,
            "EffectBlock.at" => MaterialIconKind.Diamond,
            "EffectBlock.var" => MaterialIconKind.VariableBox,
            "Keyframe" => MaterialIconKind.Diamond,
            "Path" or "ClearPath" or "OrientPath" => MaterialIconKind.VectorPolyline,
            "Mask" or "VIEW_MASKS" or "ClearMask" or "InvertMask" => MaterialIconKind.DramaMasks,
            "Bold" => MaterialIconKind.FormatBold,
            "Italic" => MaterialIconKind.FormatItalic,
            "AlignLeft" => MaterialIconKind.FormatAlignLeft,
            "AlignCenter" => MaterialIconKind.FormatAlignCenter,
            "AlignRight" => MaterialIconKind.FormatAlignRight,
            "AlignTop" => MaterialIconKind.FormatVerticalAlignTop,
            "AlignMiddle" => MaterialIconKind.FormatVerticalAlignCenter,
            "AlignBottom" => MaterialIconKind.FormatVerticalAlignBottom,
            "ClearSelectionStyle" => MaterialIconKind.FormatClear,
            "Volume" => MaterialIconKind.VolumeHigh,
            "Mute" => MaterialIconKind.VolumeOff,
            "Keyboard" or "Record" or "Shortcuts" => MaterialIconKind.Keyboard,
            "Pin" => MaterialIconKind.PinOutline,
            "Unpin" => MaterialIconKind.PinOffOutline,
            "Duplicate" => MaterialIconKind.ContentDuplicate,
            "ValidateScript" => MaterialIconKind.FileCheckOutline,
            "ResetPosition" or "ResetAutomaticPosition" => MaterialIconKind.CrosshairsGps,
            "ResetColors" => MaterialIconKind.FormatColorReset,
            "ColorTag" => MaterialIconKind.TagOutline,
            "ClearColorTag" => MaterialIconKind.TagOffOutline,
            "ManageColorTags" => MaterialIconKind.TagEditOutline,
            "ManageEffectScripts" => MaterialIconKind.FileCodeOutline,
            "AddPathPoint" => MaterialIconKind.VectorPointPlus,
            "RemovePathPoint" => MaterialIconKind.VectorPointMinus,
            "VIEW_LOG" => MaterialIconKind.TextBoxOutline,
            "END_TEXT_INPUT" => MaterialIconKind.KeyboardReturn,
            _ => MaterialIconKind.Cog
        };
    }
}
