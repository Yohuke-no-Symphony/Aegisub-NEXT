namespace AegiNext.Inference;

using System.Runtime.InteropServices;

internal static unsafe class WindowsMlCatalog
{
    private const string LIBRARY = "Microsoft.Windows.AI.MachineLearning.dll";
    private const int READY = 0;
    private const int CERTIFIED = 1;

    internal static IReadOnlyList<string> GetProviderPaths()
    {
        if (!OperatingSystem.IsWindowsVersionAtLeast(10, 0, 26100) || RuntimeInformation.ProcessArchitecture != Architecture.X64)
        {
            return [];
        }

        try
        {
            if (WinMLEpCatalogCreate(out var catalog) < 0)
            {
                return [];
            }
            try
            {
                List<string> paths = [];
                var context = GCHandle.Alloc(paths);
                try
                {
                    return WinMLEpCatalogEnumProviders(catalog, &CollectProvider, GCHandle.ToIntPtr(context)) >= 0 ? paths : [];
                }
                finally
                {
                    context.Free();
                }
            }
            finally
            {
                WinMLEpCatalogRelease(catalog);
            }
        }
        catch (Exception exception) when (exception is DllNotFoundException or EntryPointNotFoundException or BadImageFormatException)
        {
            return [];
        }
    }

    [UnmanagedCallersOnly]
    private static int CollectProvider(nint provider, WindowsMlProviderInfo* info, nint context)
    {
        if (info != null && info->ReadyState == READY && info->Certification == CERTIFIED &&
            Marshal.PtrToStringUTF8(info->Name) is "OpenVINOExecutionProvider" or "VitisAIExecutionProvider" or "DmlExecutionProvider" &&
            Marshal.PtrToStringUTF8(info->LibraryPath) is { } path && Path.IsPathFullyQualified(path) && File.Exists(path))
        {
            ((List<string>)GCHandle.FromIntPtr(context).Target!).Add(path);
        }
        return 1;
    }

    [DllImport(LIBRARY, ExactSpelling = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.ApplicationDirectory | DllImportSearchPath.System32)]
    private static extern int WinMLEpCatalogCreate(out nint catalog);

    [DllImport(LIBRARY, ExactSpelling = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.ApplicationDirectory | DllImportSearchPath.System32)]
    private static extern int WinMLEpCatalogEnumProviders(nint catalog, delegate* unmanaged<nint, WindowsMlProviderInfo*, nint, int> callback,
        nint context);

    [DllImport(LIBRARY, ExactSpelling = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.ApplicationDirectory | DllImportSearchPath.System32)]
    private static extern void WinMLEpCatalogRelease(nint catalog);
}
