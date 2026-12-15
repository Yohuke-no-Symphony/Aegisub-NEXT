using System.Runtime.InteropServices;

namespace AegiNext.Media.Runtime;

/// <summary>Parse and load the native media modules within the application directory, retaining platform and dependency diagnostics.</summary>
public static class NativeMediaLibrary
{
    /// <summary>Obtain the complete path of the adjacent modules that match the current platform.</summary>
    public static string GetPath(string moduleName)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(moduleName);
        if (moduleName is not ("aeginext_decode" or "aeginext_audio" or "aeginext_media" or "aeginext_export"))
        {
            throw new ArgumentException("Only defined AegiNext native media modules can be loaded.", nameof(moduleName));
        }
        var filename = OperatingSystem.IsWindows() ? moduleName + ".dll"
            : OperatingSystem.IsMacOS() ? "lib" + moduleName + ".dylib" : "lib" + moduleName + ".so";
        return Path.Combine(AppContext.BaseDirectory, filename);
    }

    /// <summary>Loading the adjacency module; reporting the actual path in case of missing components, mismatched architectures, or dependency failures.</summary>
    public static nint Load(string moduleName)
    {
        var path = GetPath(moduleName);
        var filename = Path.GetFileName(path);
        try
        {
            return NativeLibrary.Load(path);
        }
        catch (Exception error) when (error is DllNotFoundException or BadImageFormatException)
        {
            var reason = !File.Exists(path) ? "The runtime file is missing"
                : error is BadImageFormatException ? "The module format or architecture does not match the current process"
                : "The file exists, but its dependencies are missing or cannot be loaded";
            throw new DllNotFoundException($"Native media module {filename}: {reason}. Process architecture: {RuntimeInformation.ProcessArchitecture}; load path: {path}. Use the complete application package for the same platform/RID. Original error: {error.Message}", error);
        }
    }
}
