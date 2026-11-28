using System.Runtime.InteropServices;
using AegiNext.Export;

namespace AegiNext.Export.Tests;

public sealed class NativeExportAbiTests
{
    [Fact]
    public void CurrentContractUsesTheCompleteHardwareRequestLayout()
    {
        Assert.Equal(7U, NativeExportAbi.VERSION);
        Assert.Equal(88, Marshal.SizeOf<NativeExportRequest>());
        Assert.Equal(64, Marshal.OffsetOf<NativeExportRequest>(nameof(NativeExportRequest.EncodingMode)).ToInt32());
        Assert.Equal(68, Marshal.OffsetOf<NativeExportRequest>(nameof(NativeExportRequest.VideoBitrate)).ToInt32());
        Assert.Equal(72, Marshal.OffsetOf<NativeExportRequest>(nameof(NativeExportRequest.DecodeMode)).ToInt32());
        Assert.Equal(76, Marshal.OffsetOf<NativeExportRequest>(nameof(NativeExportRequest.DecodeReserved)).ToInt32());
        Assert.Equal(80, Marshal.OffsetOf<NativeExportRequest>(nameof(NativeExportRequest.RateControlMode)).ToInt32());
        Assert.Equal(84, Marshal.OffsetOf<NativeExportRequest>(nameof(NativeExportRequest.RateControlReserved)).ToInt32());
        Assert.Equal(512, Marshal.SizeOf<NativeExportResultInfo>());
        Assert.Equal(72, Marshal.OffsetOf<NativeExportResultInfo>(nameof(NativeExportResultInfo.FallbackReason)).ToInt32());
        Assert.Equal(328, Marshal.OffsetOf<NativeExportResultInfo>(nameof(NativeExportResultInfo.RateControlMode)).ToInt32());
        Assert.Equal(332, Marshal.OffsetOf<NativeExportResultInfo>(nameof(NativeExportResultInfo.VideoBitrate)).ToInt32());
        Assert.Equal(336, Marshal.OffsetOf<NativeExportResultInfo>(nameof(NativeExportResultInfo.Quality)).ToInt32());
        Assert.Equal(340, Marshal.OffsetOf<NativeExportResultInfo>(nameof(NativeExportResultInfo.Verification)).ToInt32());
        Assert.Equal(344, Marshal.OffsetOf<NativeExportResultInfo>(nameof(NativeExportResultInfo.Codec)).ToInt32());
        Assert.Equal(384, Marshal.OffsetOf<NativeExportResultInfo>(nameof(NativeExportResultInfo.Hdr)).ToInt32());
        Assert.Equal(480, Marshal.OffsetOf<NativeExportResultInfo>(nameof(NativeExportResultInfo.OutputVerification)).ToInt32());
        Assert.Equal(484, Marshal.OffsetOf<NativeExportResultInfo>(nameof(NativeExportResultInfo.BitratePrecision)).ToInt32());
        Assert.Equal(488, Marshal.OffsetOf<NativeExportResultInfo>(nameof(NativeExportResultInfo.OutputWidth)).ToInt32());
        Assert.Equal(492, Marshal.OffsetOf<NativeExportResultInfo>(nameof(NativeExportResultInfo.OutputHeight)).ToInt32());
        Assert.Equal(496, Marshal.OffsetOf<NativeExportResultInfo>(nameof(NativeExportResultInfo.PaddingTop)).ToInt32());
        Assert.Equal(500, Marshal.OffsetOf<NativeExportResultInfo>(nameof(NativeExportResultInfo.PaddingBottom)).ToInt32());
        Assert.Equal(504, Marshal.OffsetOf<NativeExportResultInfo>(nameof(NativeExportResultInfo.PaddingLeft)).ToInt32());
        Assert.Equal(508, Marshal.OffsetOf<NativeExportResultInfo>(nameof(NativeExportResultInfo.PaddingRight)).ToInt32());
        Assert.Equal(96, Marshal.SizeOf<NativeExportHdrMetadata>());
        Assert.Equal(32, Marshal.SizeOf<NativeExportMuxRequest>());
        Assert.Equal(24, Marshal.SizeOf<NativeExportOverlayInfo>());
        Assert.Equal(8, Marshal.OffsetOf<NativeExportOverlayInfo>(nameof(NativeExportOverlayInfo.State)).ToInt32());
        Assert.Equal(12, Marshal.OffsetOf<NativeExportOverlayInfo>(nameof(NativeExportOverlayInfo.Reserved)).ToInt32());
        Assert.Equal(16, Marshal.OffsetOf<NativeExportOverlayInfo>(nameof(NativeExportOverlayInfo.Revision)).ToInt32());
        NativeExportAbi.Validate(7, Path.Combine(Path.GetTempPath(), "aeginext_export.dll"));
    }

    [Theory]
    [InlineData(0U, 1U, 15U, 15U)]
    [InlineData(1U, 2U, 15U, 15U)]
    [InlineData(1U, 1U, 3U, 3U)]
    [InlineData(1U, 1U, 7U, 7U)]
    [InlineData(1U, 1U, 15U, 7U)]
    public void SharedCoreVersionAndCapabilitiesMustMatch(uint exportVersion, uint decodeVersion, uint exportCapabilities, uint decodeCapabilities)
    {
        var error = Assert.Throws<NotSupportedException>(() => NativeExportAbi.ValidateCore(exportVersion, decodeVersion,
            exportCapabilities, decodeCapabilities, Path.Combine(Path.GetTempPath(), "aeginext_export.dll")));
        Assert.Contains("build-native.ps1", error.Message, StringComparison.Ordinal);
        NativeExportAbi.ValidateCore(1, 1, 15, 15, Path.Combine(Path.GetTempPath(), "aeginext_export.dll"));
    }

    [Theory]
    [InlineData(0U)]
    [InlineData(1U)]
    [InlineData(2U)]
    [InlineData(3U)]
    [InlineData(4U)]
    [InlineData(5U)]
    [InlineData(6U)]
    public void MismatchIdentifiesActualLibraryAndMatchingConfigurationRecovery(uint version)
    {
        var library = Path.Combine(Path.GetTempPath(), "工程 native", "libaeginext_export.dylib");
        var error = Assert.Throws<NotSupportedException>(() => NativeExportAbi.Validate(version, library));
        Assert.Contains("required ABI 7", error.Message, StringComparison.Ordinal);
        Assert.Contains($"actual ABI {version}", error.Message, StringComparison.Ordinal);
        Assert.Contains(library, error.Message, StringComparison.Ordinal);
        Assert.Contains("./build-native.ps1 -Configuration", error.Message, StringComparison.Ordinal);
    }
}
