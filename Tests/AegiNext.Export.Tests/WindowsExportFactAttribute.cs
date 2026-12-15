namespace AegiNext.Export.Tests;

/// <summary>Only on Windows operating systems should the verification of the actual deletion of file sharing locks be performed.</summary>
[AttributeUsage(AttributeTargets.Method)]
public sealed class WindowsExportFactAttribute : FactAttribute
{
    /// <summary>The Windows file lock feature is enabled on this platform. Please proceed with the test.</summary>
    public WindowsExportFactAttribute()
    {
        if (!OperatingSystem.IsWindows())
        {
            Skip = "The Windows File Sharing Lock test needs to be run on a Windows operating system.";
        }
    }
}
