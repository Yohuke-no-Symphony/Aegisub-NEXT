namespace AegiNext.Desktop.Windowing;

internal sealed record SavedWindowSize(double Width, double Height)
{
    internal bool IsValid => double.IsFinite(Width) && Width > 0 && double.IsFinite(Height) && Height > 0;
}
