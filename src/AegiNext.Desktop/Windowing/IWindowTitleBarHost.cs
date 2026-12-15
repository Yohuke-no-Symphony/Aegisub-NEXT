using AegiNext.Desktop.Controls.Common;

namespace AegiNext.Desktop.Windowing;

/// <summary>The window registrar takes over the ownership of the existing title bar and decorative elements of the independent windows.</summary>
internal interface IWindowTitleBarHost
{
    WindowTitleBar TitleBar { get; }
    void ReleaseStandaloneChrome();
}
