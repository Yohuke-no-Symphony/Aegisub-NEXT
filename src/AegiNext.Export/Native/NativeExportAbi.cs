using System.Runtime.InteropServices;

namespace AegiNext.Export;

internal static class NativeExportAbi
{
    internal const uint VERSION = 7;
    internal const uint REQUEST_SIZE = 88;
    internal const uint RESULT_SIZE = 512;
    internal const uint OVERLAY_SIZE = 24;
    private const uint CORE_VERSION = 1;
    private const uint CORE_CAPABILITIES = 15;

    internal static void ValidateCore(uint exportVersion, uint decodeVersion, uint exportCapabilities, uint decodeCapabilities, string libraryPath)
    {
        if (exportVersion == CORE_VERSION && decodeVersion == exportVersion && exportCapabilities == decodeCapabilities &&
            (exportCapabilities & CORE_CAPABILITIES) == CORE_CAPABILITIES)
        {
            return;
        }

        throw new NotSupportedException($"The native export and preview media cores do not match: export {exportVersion}, decode {decodeVersion}," +
            $" export capabilities {exportCapabilities}, decode capabilities {decodeCapabilities}; load path: {libraryPath}. " +
            "Rebuild the native libraries with build-native.ps1, then rebuild the application and worker in the same configuration.");
    }

    internal static void Validate(uint nativeVersion, string libraryPath)
    {
        var requestSize = Marshal.SizeOf<NativeExportRequest>();
        var resultSize = Marshal.SizeOf<NativeExportResultInfo>();
        var overlaySize = Marshal.SizeOf<NativeExportOverlayInfo>();
        if (nativeVersion == VERSION && requestSize == REQUEST_SIZE && resultSize == RESULT_SIZE && overlaySize == OVERLAY_SIZE)
        {
            return;
        }

        throw new NotSupportedException($"Native export ABI mismatch: required ABI {VERSION}, actual ABI {nativeVersion};" +
            $" request structure requires {REQUEST_SIZE} bytes, actual {requestSize} bytes; process architecture: {RuntimeInformation.ProcessArchitecture};" +
            $" result structure requires {RESULT_SIZE} bytes, actual {resultSize} bytes;" +
            $" overlay structure requires {OVERLAY_SIZE} bytes, actual {overlaySize} bytes;" +
            $" load path: {libraryPath}. Run pwsh -NoProfile -File ./build-native.ps1 -Configuration Debug (or Release), " +
            "then rebuild the application and worker in the same configuration.");
    }
}
