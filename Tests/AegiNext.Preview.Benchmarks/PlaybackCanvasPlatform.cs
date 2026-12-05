using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using AegiNext.Media.Decoding;

namespace AegiNext.Preview.Benchmarks;

internal static class PlaybackCanvasPlatform
{
    private const uint GL_RENDERER = 0x1F01;

    [SupportedOSPlatform("windows")]
    internal static unsafe string? ReadCurrentAngleRenderer()
    {
        if (!NativeLibrary.TryLoad(Path.Combine(AppContext.BaseDirectory, "av_libglesv2.dll"), out var library))
        {
            return null;
        }
        try
        {
            if (!NativeLibrary.TryGetExport(library, "EGL_GetProcAddress", out var entry))
            {
                return null;
            }
            var getProcAddress = (delegate* unmanaged[Stdcall]<byte*, nint>)entry;
            fixed (byte* name = "glGetString\0"u8)
            {
                var getString = (delegate* unmanaged[Stdcall]<uint, nint>)getProcAddress(name);
                return getString == null ? null : Marshal.PtrToStringAnsi(getString(GL_RENDERER));
            }
        }
        finally
        {
            NativeLibrary.Free(library);
        }
    }

    internal static unsafe uint? ReadDecoderFeatures()
    {
        if (!NativeLibrary.TryLoad("aeginext_decode", typeof(FfmpegVideoDecoder).Assembly, null, out var library))
        {
            return null;
        }
        try
        {
            return NativeLibrary.TryGetExport(library, "an_decode_features", out var entry)
                ? ((delegate* unmanaged[Cdecl]<uint>)entry)() : null;
        }
        finally
        {
            NativeLibrary.Free(library);
        }
    }
}
