using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using Avalonia;
using Avalonia.Controls;

namespace AegiNext.Desktop.Windowing;

[SupportedOSPlatform("macos")]
internal static partial class MacOsWindowColorSpace
{
    private const string OBJC_LIBRARY = "/usr/lib/libobjc.A.dylib";
    private static readonly nint colorSpaceClass = LookUpClass("NSColorSpace");
    private static readonly nint srgbColorSpaceSelector = RegisterSelector("sRGBColorSpace");
    private static readonly nint colorSpaceSelector = RegisterSelector("colorSpace");
    private static readonly nint setColorSpaceSelector = RegisterSelector("setColorSpace:");
    private static readonly nint isEqualSelector = RegisterSelector("isEqual:");

    private static IDisposable? registration;

    internal static void Install()
    {
        registration ??= Visual.IsVisibleProperty.Changed.AddClassHandler<TopLevel>((topLevel, _) =>
        {
            if (topLevel.IsVisible)
            {
                ApplySrgb(topLevel);
                topLevel.ScalingChanged += OnScalingChanged;
            }
            else
            {
                topLevel.ScalingChanged -= OnScalingChanged;
            }
        });
    }

    private static void OnScalingChanged(object? sender, EventArgs args)
    {
        if (sender is TopLevel topLevel)
        {
            ApplySrgb(topLevel);
        }
    }

    private static void ApplySrgb(TopLevel topLevel)
    {
        if (topLevel.TryGetPlatformHandle() is { HandleDescriptor: "NSWindow", Handle: not 0 } handle)
        {
            ApplySrgb(handle.Handle);
        }
    }

    private static void ApplySrgb(nint window)
    {
        var srgb = GetObject(colorSpaceClass, srgbColorSpaceSelector);
        var current = GetObject(window, colorSpaceSelector);
        if (IsEqual(current, isEqualSelector, srgb) == 0)
        {
            SetObject(window, setColorSpaceSelector, srgb);
        }
    }

    [LibraryImport(OBJC_LIBRARY, EntryPoint = "objc_lookUpClass", StringMarshalling = StringMarshalling.Utf8)]
    private static partial nint LookUpClass(string name);

    [LibraryImport(OBJC_LIBRARY, EntryPoint = "sel_registerName", StringMarshalling = StringMarshalling.Utf8)]
    private static partial nint RegisterSelector(string name);

    [LibraryImport(OBJC_LIBRARY, EntryPoint = "objc_msgSend")]
    private static partial nint GetObject(nint receiver, nint selector);

    [LibraryImport(OBJC_LIBRARY, EntryPoint = "objc_msgSend")]
    private static partial byte IsEqual(nint receiver, nint selector, nint value);

    [LibraryImport(OBJC_LIBRARY, EntryPoint = "objc_msgSend")]
    private static partial void SetObject(nint receiver, nint selector, nint value);
}
