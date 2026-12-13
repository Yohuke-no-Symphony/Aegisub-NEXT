using System.Buffers;
using System.Runtime.InteropServices;
using System.Text;
using AegiNext.Koumori;

namespace AegiNext.Desktop.Speech;

internal sealed class SpeakerWaveFile : IKoumoriAudioSource
{
    internal const int SAMPLE_RATE = 16_000;
    private const int CONTEXT_SAMPLES = 4 * SAMPLE_RATE;
    private const string BEFORE = ".before.wav";
    private const string AFTER = ".after.wav";
    private readonly string path;
    private readonly long dataOffset;

    internal SpeakerWaveFile(string path)
    {
        this.path = path;
        using var input = OpenRead();
        using var reader = new BinaryReader(input);
        var riff = reader.ReadUInt32();
        reader.ReadUInt32();
        if (riff is not (0x46464952 or 0x34364652) || reader.ReadUInt32() != 0x45564157)
        {
            throw new InvalidDataException("The file is not a PCM WAV.");
        }
        var validFormat = false;
        long extendedSize = 0;
        while (input.Position + 8 <= input.Length)
        {
            var id = reader.ReadUInt32();
            var size = (long)reader.ReadUInt32();
            var start = input.Position;
            if (id == 0x61746164 && size == uint.MaxValue)
            {
                size = extendedSize;
            }
            if (size > input.Length - start)
            {
                throw new InvalidDataException("Truncated WAV chunk.");
            }
            if (id == 0x34367364 && size >= 24)
            {
                reader.ReadInt64();
                extendedSize = reader.ReadInt64();
            }
            if (id == 0x20746d66 && size >= 16)
            {
                validFormat = reader.ReadUInt16() == 1 && reader.ReadUInt16() == 1 &&
                    reader.ReadInt32() == SAMPLE_RATE && reader.ReadInt32() == SAMPLE_RATE * 2 &&
                    reader.ReadUInt16() == 2 && reader.ReadUInt16() == 16;
            }
            if (id == 0x61746164 && validFormat && size > 0 && size % 2 == 0)
            {
                dataOffset = start;
                SampleCount = size / 2;
                return;
            }
            input.Position = start + size + (size & 1);
        }
        throw new InvalidDataException("Expected a nonempty 16 kHz mono 16-bit PCM WAV.");
    }

    public long SampleCount { get; }

    internal (long Start, float[] Pcm) ReadDiarizationWindow(long coreStart, long coreEnd)
    {
        if (coreStart < 0 || coreEnd <= coreStart || coreEnd > SampleCount)
        {
            throw new ArgumentOutOfRangeException(nameof(coreEnd));
        }

        var start = coreStart - CONTEXT_SAMPLES;
        var end = checked(coreEnd + CONTEXT_SAMPLES);
        var before = start < 0 && File.Exists(path + BEFORE) ? new SpeakerWaveFile(path + BEFORE) : null;
        var after = end > SampleCount && File.Exists(path + AFTER) ? new SpeakerWaveFile(path + AFTER) : null;
        start = Math.Max(start, -(before?.SampleCount ?? 0));
        end = Math.Min(end, SampleCount + (after?.SampleCount ?? 0));
        var pcm = new float[checked((int)(end - start))];
        if (before is not null)
        {
            before.Read(before.SampleCount + start, pcm.AsSpan(0, checked((int)-start)));
        }
        var from = Math.Max(0, start);
        var to = Math.Min(SampleCount, end);
        Read(from, pcm.AsSpan(checked((int)(from - start)), checked((int)(to - from))));
        if (after is not null)
        {
            after.Read(0, pcm.AsSpan(checked((int)(to - start))));
        }
        return (start, pcm);
    }

    internal void DeleteDiarizationContext()
    {
        File.Delete(path + BEFORE);
        File.Delete(path + AFTER);
    }

    internal float[] Read(long start, int count)
    {
        var result = new float[count];
        Read(start, result);
        return result;
    }

    private int Read(long start, Span<float> destination)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(start);
        var count = (int)Math.Clamp(SampleCount - start, 0, destination.Length);
        if (count == 0)
        {
            return 0;
        }
        using var input = OpenRead();
        input.Position = dataOffset + start * 2;
        var buffer = ArrayPool<short>.Shared.Rent(Math.Min(count, 32768));
        try
        {
            var position = 0;
            while (position < count)
            {
                var chunk = buffer.AsSpan(0, Math.Min(buffer.Length, count - position));
                input.ReadExactly(MemoryMarshal.AsBytes(chunk));
                for (var i = 0; i < chunk.Length; i++)
                {
                    destination[position++] = chunk[i] / 32768f;
                }
            }
            return count;
        }
        finally
        {
            ArrayPool<short>.Shared.Return(buffer);
        }
    }

    public ValueTask<int> ReadAsync(long startSample, Memory<float> destination, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return new(Read(startSample, destination.Span));
    }

    internal async Task CopyRangeAsync(long start, long end, string destination, CancellationToken cancellationToken)
    {
        if (start < 0 || end <= start || end > SampleCount)
        {
            throw new ArgumentOutOfRangeException(nameof(end));
        }
        var size = checked((end - start) * 2);
        using var input = OpenRead();
        input.Position = dataOffset + start * 2;
        var output = new FileStream(destination, FileMode.CreateNew, FileAccess.Write, FileShare.None);
        try
        {
            await using (output.ConfigureAwait(false))
            {
                WriteHeader(output, size);
                var buffer = ArrayPool<byte>.Shared.Rent(65536);
                try
                {
                    var remaining = size;
                    while (remaining > 0)
                    {
                        var slice = buffer.AsMemory(0, (int)Math.Min(remaining, buffer.Length));
                        await input.ReadExactlyAsync(slice, cancellationToken).ConfigureAwait(false);
                        await output.WriteAsync(slice, cancellationToken).ConfigureAwait(false);
                        remaining -= slice.Length;
                    }
                }
                finally
                {
                    ArrayPool<byte>.Shared.Return(buffer);
                }
            }
        }
        catch
        {
            File.Delete(destination);
            throw;
        }
    }

    internal static async Task WriteAnalysisInputAsync(string destination, IKoumoriAudioSource source,
        KoumoriAnalysisRange selection, Action<long, long>? progress, CancellationToken token)
    {
        await WriteAsync(destination, source, selection, progress, token).ConfigureAwait(false);
        if (selection.StartSample > 0)
        {
            var before = new KoumoriAnalysisRange(Math.Max(0, selection.StartSample - CONTEXT_SAMPLES), selection.StartSample);
            await WriteAsync(destination + BEFORE, source, before, null, token).ConfigureAwait(false);
        }
        if (selection.EndSample < source.SampleCount)
        {
            var after = new KoumoriAnalysisRange(selection.EndSample, Math.Min(source.SampleCount, selection.EndSample + CONTEXT_SAMPLES));
            await WriteAsync(destination + AFTER, source, after, null, token).ConfigureAwait(false);
        }
    }

    internal static async Task WriteAsync(string destination, IKoumoriAudioSource source, KoumoriAnalysisRange selection,
        Action<long, long>? progress, CancellationToken token)
    {
        var total = selection.EndSample - selection.StartSample;
        if (selection.StartSample < 0 || total <= 0 || selection.EndSample > source.SampleCount)
        {
            throw new ArgumentOutOfRangeException(nameof(selection));
        }
        token.ThrowIfCancellationRequested();
        await using var output = new FileStream(destination, FileMode.CreateNew, FileAccess.Write, FileShare.None);
        WriteHeader(output, checked(total * 2));
        var samples = new float[65_536];
        long position = 0;
        while (position < total)
        {
            token.ThrowIfCancellationRequested();
            var length = (int)Math.Min(samples.Length, total - position);
            var count = await source.ReadAsync(selection.StartSample + position, samples.AsMemory(0, length), token)
                .ConfigureAwait(false);
            if (count <= 0 || count > length)
            {
                throw new EndOfStreamException("The selected audio range is incomplete.");
            }
            WritePcm(output, samples.AsSpan(0, count));
            position += count;
            progress?.Invoke(position, total);
        }
    }

    internal static void Write(string destination, ReadOnlySpan<float> samples)
    {
        using var output = new FileStream(destination, FileMode.CreateNew, FileAccess.Write, FileShare.None);
        WriteHeader(output, samples.Length * 2L);
        WritePcm(output, samples);
    }

    private static void WritePcm(Stream output, ReadOnlySpan<float> samples)
    {
        Span<short> pcm = stackalloc short[2048];
        while (!samples.IsEmpty)
        {
            var count = Math.Min(samples.Length, pcm.Length);
            for (var i = 0; i < count; i++)
            {
                pcm[i] = (short)Math.Clamp(MathF.Round(samples[i] * 32768), short.MinValue, short.MaxValue);
            }
            output.Write(MemoryMarshal.AsBytes(pcm[..count]));
            samples = samples[count..];
        }
    }

    private static void WriteHeader(Stream output, long size)
    {
        using var writer = new BinaryWriter(output, Encoding.UTF8, leaveOpen: true);
        var extended = size > uint.MaxValue - 36;
        writer.Write(extended ? "RF64"u8 : "RIFF"u8);
        writer.Write(extended ? uint.MaxValue : checked((uint)(size + 36)));
        writer.Write("WAVE"u8);
        if (extended)
        {
            writer.Write("ds64"u8);
            writer.Write(28);
            writer.Write(checked(size + 72));
            writer.Write(size);
            writer.Write(size / 2);
            writer.Write(0);
        }
        writer.Write("fmt "u8);
        writer.Write(16);
        writer.Write((short)1);
        writer.Write((short)1);
        writer.Write(SAMPLE_RATE);
        writer.Write(SAMPLE_RATE * 2);
        writer.Write((short)2);
        writer.Write((short)16);
        writer.Write("data"u8);
        writer.Write(extended ? uint.MaxValue : checked((uint)size));
    }

    private FileStream OpenRead() => new(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
}
