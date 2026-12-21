namespace AegiNext.Inference;

using System.Runtime.InteropServices;

/// <summary>Checks physical adapters independently of engine and model support.</summary>
public static class InferenceHardware
{
    internal const uint INTEL = 0x8086;
    internal const uint AMD = 0x1002;

    public static bool IsAppleSilicon => OperatingSystem.IsMacOS() && RuntimeInformation.ProcessArchitecture == Architecture.Arm64;
    public static bool HasGpu => OperatingSystem.IsMacOS() ? HasMetalDevice() : DxCoreAdapter.AnyGpu();
    public static bool HasIntelNpu => DxCoreAdapter.AnyNpu(INTEL);
    public static bool HasAmdNpu => DxCoreAdapter.AnyNpu(AMD);
    public static bool HasNpu => HasIntelNpu || HasAmdNpu;

    /// <summary>Enumerates locally installed Windows ML providers without installing or updating them.</summary>
    public static IReadOnlyList<string> GetProviderPaths() => WindowsMlCatalog.GetProviderPaths();

    private static bool HasMetalDevice()
    {
        var device = MTLCreateSystemDefaultDevice();
        if (device == 0)
        {
            return false;
        }
        objc_release(device);
        return true;
    }

    [DllImport("/System/Library/Frameworks/Metal.framework/Metal")]
    private static extern nint MTLCreateSystemDefaultDevice();

    [DllImport("/usr/lib/libobjc.A.dylib")]
    private static extern void objc_release(nint device);
}
