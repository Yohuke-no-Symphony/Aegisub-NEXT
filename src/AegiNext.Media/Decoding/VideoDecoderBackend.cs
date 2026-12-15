namespace AegiNext.Media.Decoding;

/// <summary>The decoding backend responsible for processing the actual images that are delivered.</summary>
public enum VideoDecoderBackend
{
    Software = 0,
    VideoToolbox = 1,
    D3D11VA = 2,
    Vulkan = 3
}
