namespace AegiNext.Desktop.Automation;

internal sealed record McpCapturedFrame(string Path, long RequestedTimeUs, long FrameTimeUs, int Width, int Height,
    int? ImageIndex);
