namespace AegiNext.Desktop.Layouts;

internal static class WorkbenchPanelIds
{
    public const string PREVIEW = "preview";
    public const string VIDEO_INFO = "videoInfo";
    public const string TIMELINE = "timeline";
    public const string SUBTITLES = "subtitles";
    public const string STYLES = "styles";
    public const string EFFECTS = "effects";
    public const string EFFECT_PRESETS = "effectPresets";
    public const string EXPORT = "export";
    public const string LOG = "log";
    public const string ASSETS = "assets";
    public const string DRAWING_TOOLS = "drawingTools";
    public const string MASKS = "masks";
    public const string SUBTITLE_DETAILS = "subtitleDetails";
    public const string SPEECH_ANALYSIS = "speechAnalysis";

    public static IReadOnlyList<string> All { get; } =
        [PREVIEW, TIMELINE, SUBTITLES, STYLES, EFFECTS, EXPORT, LOG, SUBTITLE_DETAILS, MASKS, ASSETS, DRAWING_TOOLS, EFFECT_PRESETS, VIDEO_INFO, SPEECH_ANALYSIS];
}
