using System.Runtime.InteropServices;

namespace AegiNext.Rendering.Fonts;

// Background font jobs do not run inside the main event loop's autorelease pool.
// The pool must drain on the same thread, before handing the result back to the caller.
internal readonly ref partial struct MacFontAutoreleasePool
{
    private const string OBJC_LIBRARY = "/usr/lib/libobjc.A.dylib";
    private readonly nint pool;

    private MacFontAutoreleasePool(nint pool)
    {
        this.pool = pool;
    }

    internal static MacFontAutoreleasePool Create()
    {
        return OperatingSystem.IsMacOS()
            ? new(GetObject(GetClass("NSAutoreleasePool"), RegisterSelector("new"))) : default;
    }

    public void Dispose()
    {
        if (pool != 0)
        {
            SendVoid(pool, RegisterSelector("drain"));
        }
    }

    [LibraryImport(OBJC_LIBRARY, EntryPoint = "objc_getClass", StringMarshalling = StringMarshalling.Utf8)]
    private static partial nint GetClass(string name);

    [LibraryImport(OBJC_LIBRARY, EntryPoint = "sel_registerName", StringMarshalling = StringMarshalling.Utf8)]
    private static partial nint RegisterSelector(string name);

    [LibraryImport(OBJC_LIBRARY, EntryPoint = "objc_msgSend")]
    private static partial nint GetObject(nint receiver, nint selector);

    [LibraryImport(OBJC_LIBRARY, EntryPoint = "objc_msgSend")]
    private static partial void SendVoid(nint receiver, nint selector);
}
