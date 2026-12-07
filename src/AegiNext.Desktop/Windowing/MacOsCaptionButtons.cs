using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using Avalonia;

namespace AegiNext.Desktop.Windowing;

[SupportedOSPlatform("macos")]
internal static partial class MacOsCaptionButtons
{
    private const string OBJC_LIBRARY = "/usr/lib/libobjc.A.dylib";
    private const nuint FULL_SCREEN_STYLE_MASK = 1 << 14;
    private const nint TOOLBAR_STYLE_UNIFIED_COMPACT = 4;
    private const nint TITLEBAR_SEPARATOR_NONE = 1;
    private static readonly nint standardButtonSelector = RegisterSelector("standardWindowButton:");
    private static readonly nint boundsSelector = RegisterSelector("bounds");
    private static readonly nint contentViewSelector = RegisterSelector("contentView");
    private static readonly nint convertRectSelector = RegisterSelector("convertRect:toView:");
    private static readonly nint hiddenSelector = RegisterSelector("isHiddenOrHasHiddenAncestor");
    private static readonly nint flippedSelector = RegisterSelector("isFlipped");
    private static readonly nint windowSelector = RegisterSelector("window");
    private static readonly nint styleMaskSelector = RegisterSelector("styleMask");
    private static readonly nint toolbarSelector = RegisterSelector("toolbar");
    private static readonly nint setToolbarSelector = RegisterSelector("setToolbar:");
    private static readonly nint setToolbarStyleSelector = RegisterSelector("setToolbarStyle:");
    private static readonly nint setTitlebarSeparatorStyleSelector = RegisterSelector("setTitlebarSeparatorStyle:");
    private static readonly nint newSelector = RegisterSelector("new");
    private static readonly nint releaseSelector = RegisterSelector("release");

    internal static bool IsFullScreen(nint window)
    {
        return (GetStyleMask(window, styleMaskSelector) & FULL_SCREEN_STYLE_MASK) != 0;
    }

    internal static void EnsureToolbar(nint window)
    {
        if (GetObject(window, toolbarSelector) != 0)
        {
            return;
        }

        var toolbar = GetObject(LookUpClass("NSToolbar"), newSelector);
        if (toolbar == 0)
        {
            return;
        }

        try
        {
            SetValue(window, setToolbarSelector, toolbar);
            SetValue(window, setToolbarStyleSelector, TOOLBAR_STYLE_UNIFIED_COMPACT);
            SetValue(window, setTitlebarSeparatorStyleSelector, TITLEBAR_SEPARATOR_NONE);
        }
        finally
        {
            Send(toolbar, releaseSelector);
        }
    }

    internal static void RemoveToolbar(nint window)
    {
        if (GetObject(window, toolbarSelector) != 0)
        {
            SetValue(window, setToolbarSelector, 0);
        }
    }

    internal static Rect MeasureBounds(nint window)
    {
        var content = GetObject(window, contentViewSelector);
        if (content == 0)
        {
            return default;
        }

        var contentBounds = GetBounds(content);
        var contentIsFlipped = GetBoolean(content, flippedSelector) != 0;
        var result = default(Rect);
        for (var i = 0; i < 3; i++)
        {
            var button = GetVisibleButton(window, i);
            if (button == 0)
            {
                continue;
            }

            var rect = ConvertRect(button, GetBounds(button), content);
            var x = rect.X - contentBounds.X;
            var y = contentIsFlipped ? rect.Y - contentBounds.Y : contentBounds.Y + contentBounds.Height - rect.Y - rect.Height;
            if (!double.IsFinite(x) || !double.IsFinite(y) || !double.IsFinite(rect.Width) || !double.IsFinite(rect.Height) ||
                rect.Width <= 0 || rect.Height <= 0)
            {
                continue;
            }

            var bounds = new Rect(x, y, rect.Width, rect.Height);
            result = result.Width > 0 ? result.Union(bounds) : bounds;
        }

        return result;
    }

    internal static int CountVisible(nint window)
    {
        var count = 0;
        for (var i = 0; i < 3; i++)
        {
            if (GetVisibleButton(window, i) != 0)
            {
                count++;
            }
        }

        return count;
    }

    private static nint GetVisibleButton(nint window, int index)
    {
        var button = GetButton(window, standardButtonSelector, index);
        return button != 0 && GetBoolean(button, hiddenSelector) == 0 && GetObject(button, windowSelector) == window
            ? button
            : 0;
    }

    private static MacOsRect GetBounds(nint view)
    {
        if (RuntimeInformation.ProcessArchitecture != Architecture.X64)
        {
            return GetRectArm(view, boundsSelector);
        }

        GetRectIntel(out var bounds, view, boundsSelector);
        return bounds;
    }

    private static MacOsRect ConvertRect(nint view, MacOsRect rect, nint target)
    {
        if (RuntimeInformation.ProcessArchitecture != Architecture.X64)
        {
            return ConvertRectArm(view, convertRectSelector, rect, target);
        }

        ConvertRectIntel(out var converted, view, convertRectSelector, rect, target);
        return converted;
    }

    [LibraryImport(OBJC_LIBRARY, EntryPoint = "sel_registerName", StringMarshalling = StringMarshalling.Utf8)]
    private static partial nint RegisterSelector(string name);

    [LibraryImport(OBJC_LIBRARY, EntryPoint = "objc_lookUpClass", StringMarshalling = StringMarshalling.Utf8)]
    private static partial nint LookUpClass(string name);

    [LibraryImport(OBJC_LIBRARY, EntryPoint = "objc_msgSend")]
    private static partial nint GetButton(nint receiver, nint selector, nint button);

    [LibraryImport(OBJC_LIBRARY, EntryPoint = "objc_msgSend")]
    private static partial nint GetObject(nint receiver, nint selector);

    [LibraryImport(OBJC_LIBRARY, EntryPoint = "objc_msgSend")]
    private static partial nuint GetStyleMask(nint receiver, nint selector);

    [LibraryImport(OBJC_LIBRARY, EntryPoint = "objc_msgSend")]
    private static partial byte GetBoolean(nint receiver, nint selector);

    [LibraryImport(OBJC_LIBRARY, EntryPoint = "objc_msgSend")]
    private static partial void Send(nint receiver, nint selector);

    [LibraryImport(OBJC_LIBRARY, EntryPoint = "objc_msgSend")]
    private static partial void SetValue(nint receiver, nint selector, nint value);

    [LibraryImport(OBJC_LIBRARY, EntryPoint = "objc_msgSend")]
    private static partial MacOsRect GetRectArm(nint receiver, nint selector);

    [LibraryImport(OBJC_LIBRARY, EntryPoint = "objc_msgSend_stret")]
    private static partial void GetRectIntel(out MacOsRect rect, nint receiver, nint selector);

    [LibraryImport(OBJC_LIBRARY, EntryPoint = "objc_msgSend")]
    private static partial MacOsRect ConvertRectArm(nint receiver, nint selector, MacOsRect rect, nint target);

    [LibraryImport(OBJC_LIBRARY, EntryPoint = "objc_msgSend_stret")]
    private static partial void ConvertRectIntel(out MacOsRect converted, nint receiver, nint selector, MacOsRect rect, nint target);
}
