namespace AegiNext.Inference;

using System.Runtime.InteropServices;

[StructLayout(LayoutKind.Sequential)]
internal readonly struct WindowsMlProviderInfo
{
    internal readonly nint Name;
    internal readonly nint Version;
    internal readonly nint PackageFamilyName;
    internal readonly nint LibraryPath;
    internal readonly nint PackageRootPath;
    internal readonly int ReadyState;
    internal readonly int Certification;
}
