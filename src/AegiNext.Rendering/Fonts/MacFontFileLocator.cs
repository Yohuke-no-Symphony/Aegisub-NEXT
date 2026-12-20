using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Text;

namespace AegiNext.Rendering.Fonts;

[SupportedOSPlatform("macos")]
internal static partial class MacFontFileLocator
{
    private const string CORE_TEXT = "/System/Library/Frameworks/CoreText.framework/CoreText";
    private const string CORE_FOUNDATION = "/System/Library/Frameworks/CoreFoundation.framework/CoreFoundation";
    private const uint UTF8_ENCODING = 0x08000100;

    internal static string? GetPath(string name)
    {
        var library = NativeLibrary.Load(CORE_TEXT);
        nint identifier = 0;
        nint font = 0;
        nint url = 0;
        try
        {
            identifier = CreateString(0, name, UTF8_ENCODING);
            if (identifier == 0)
            {
                return null;
            }
            font = CreateFont(identifier, 0, 0);
            if (font == 0)
            {
                return null;
            }
            var attribute = Marshal.ReadIntPtr(NativeLibrary.GetExport(library, "kCTFontURLAttribute"));
            url = CopyAttribute(font, attribute);
            if (url == 0)
            {
                return null;
            }
            return ReadPath(url);
        }
        finally
        {
            if (url != 0)
            {
                Release(url);
            }
            if (font != 0)
            {
                Release(font);
            }
            if (identifier != 0)
            {
                Release(identifier);
            }
            NativeLibrary.Free(library);
        }
    }

    // Static faces and variable instances can share PostScript names. A name lookup only returns one of them.
    internal static IEnumerable<string> GetFamilyPaths(string familyName)
    {
        var library = NativeLibrary.Load(CORE_TEXT);
        nint name = 0;
        nint attributes = 0;
        nint mandatory = 0;
        nint descriptor = 0;
        nint matches = 0;
        try
        {
            var familyKey = Marshal.ReadIntPtr(NativeLibrary.GetExport(library, "kCTFontFamilyNameAttribute"));
            var urlKey = Marshal.ReadIntPtr(NativeLibrary.GetExport(library, "kCTFontURLAttribute"));
            name = CreateString(0, familyName, UTF8_ENCODING);
            if (name == 0)
            {
                yield break;
            }
            attributes = CreateDictionary(0, in familyKey, in name, 1, 0, 0);
            mandatory = CreateSet(0, in familyKey, 1, 0);
            if (attributes == 0 || mandatory == 0)
            {
                yield break;
            }
            descriptor = CreateDescriptor(attributes);
            matches = descriptor == 0 ? 0 : CopyMatches(descriptor, mandatory);
            var count = matches == 0 ? 0 : ArrayCount(matches);
            for (nint index = 0; index < count; index++)
            {
                var url = CopyDescriptorAttribute(ArrayValue(matches, index), urlKey);
                if (url != 0)
                {
                    try
                    {
                        if (ReadPath(url) is { } path)
                        {
                            yield return path;
                        }
                    }
                    finally
                    {
                        Release(url);
                    }
                }
            }
        }
        finally
        {
            foreach (var item in new[] { matches, descriptor, mandatory, attributes, name })
            {
                if (item != 0)
                {
                    Release(item);
                }
            }
            NativeLibrary.Free(library);
        }
    }

    private static string? ReadPath(nint url)
    {
        var buffer = new byte[32768];
        if (GetFileSystemRepresentation(url, 1, buffer, buffer.Length) == 0)
        {
            return null;
        }
        var length = Array.IndexOf(buffer, (byte)0);
        return length < 0 ? null : Encoding.UTF8.GetString(buffer, 0, length);
    }

    [LibraryImport(CORE_FOUNDATION, EntryPoint = "CFDictionaryCreate")]
    private static partial nint CreateDictionary(nint allocator, in nint key, in nint value, nint count, nint keyCallbacks, nint valueCallbacks);

    [LibraryImport(CORE_FOUNDATION, EntryPoint = "CFSetCreate")]
    private static partial nint CreateSet(nint allocator, in nint value, nint count, nint callbacks);

    [LibraryImport(CORE_TEXT, EntryPoint = "CTFontDescriptorCreateWithAttributes")]
    private static partial nint CreateDescriptor(nint attributes);

    [LibraryImport(CORE_TEXT, EntryPoint = "CTFontDescriptorCreateMatchingFontDescriptors")]
    private static partial nint CopyMatches(nint descriptor, nint mandatory);

    [LibraryImport(CORE_FOUNDATION, EntryPoint = "CFArrayGetCount")]
    private static partial nint ArrayCount(nint array);

    [LibraryImport(CORE_FOUNDATION, EntryPoint = "CFArrayGetValueAtIndex")]
    private static partial nint ArrayValue(nint array, nint index);

    [LibraryImport(CORE_TEXT, EntryPoint = "CTFontDescriptorCopyAttribute")]
    private static partial nint CopyDescriptorAttribute(nint descriptor, nint key);

    [LibraryImport(CORE_FOUNDATION, EntryPoint = "CFStringCreateWithCString", StringMarshalling = StringMarshalling.Utf8)]
    private static partial nint CreateString(nint allocator, string text, uint encoding);

    [LibraryImport(CORE_TEXT, EntryPoint = "CTFontCreateWithName")]
    private static partial nint CreateFont(nint name, double size, nint matrix);

    [LibraryImport(CORE_TEXT, EntryPoint = "CTFontCopyAttribute")]
    private static partial nint CopyAttribute(nint font, nint attribute);

    [LibraryImport(CORE_FOUNDATION, EntryPoint = "CFURLGetFileSystemRepresentation")]
    private static partial byte GetFileSystemRepresentation(nint url, byte resolveAgainstBase, [Out] byte[] buffer, nint length);

    [LibraryImport(CORE_FOUNDATION, EntryPoint = "CFRelease")]
    private static partial void Release(nint value);
}
