using System.Diagnostics;
using System.Security.Cryptography;
using System.Text.Json;
using AegiNext.Core.Timing;
using AegiNext.Desktop.Koumori;
using AegiNext.Inference;
using AegiNext.Koumori;
using AegiNext.Mcp.Protocol;

namespace AegiNext.Desktop.Speech;

// Cache timing and quantized subtitle coverage. Never store audio, speaker
// identities, embeddings or Nemotron activity tracks here.
internal sealed class SpeakerTimingCache
{
    private const int MAX_BYTES = 16 * 1024 * 1024;
    private const int MAX_ENTRIES = 16;
    private const string EXTENSION = ".timing";
    private static readonly JsonSerializerOptions options = new() { IgnoreReadOnlyProperties = true };
    private readonly string directory;
    private readonly string key;
    private readonly string file;
    private readonly KoumoriAnalysisRange range;
    private readonly string model;

    internal sealed record Hit(KoumoriAnalysisResult Result, SpeakerFrameCoverage Coverage);
    private sealed record Entry(string Key, KoumoriSegment[] Segments, KoumoriBoundary[] Boundaries,
        KoumoriBoundary[] Peaks, SpeakerFrameCoverage Coverage);

    internal SpeakerTimingCache(string root, string path, int stream, long length, DateTime modified, MediaTime origin,
        MediaTime duration, KoumoriAnalysisRange range, string modelIdentity, string model, InferenceBackend? backend)
    {
        this.range = range;
        this.model = model;
        var identity = JsonSerializer.SerializeToUtf8Bytes(new
        {
            Pcm = KoumoriMediaSource.PCM_CONTRACT, Engine = typeof(KoumoriAnalyzer).Module.ModuleVersionId,
            Path = Path.GetFullPath(path), stream, length, ModifiedUtc = modified.Ticks, origin, duration,
            range, modelIdentity, model, backend
        });
        key = Convert.ToHexString(SHA256.HashData(identity));
        directory = Path.Combine(root, "caches", "speaker-timing", "v2");
        file = Path.Combine(directory, key + EXTENSION);
    }

    private bool Redirected()
    {
        for (var current = new DirectoryInfo(directory); current is not null; current = current.Parent)
        {
            if (current.Exists && current.Attributes.HasFlag(FileAttributes.ReparsePoint))
            {
                return true;
            }
            if (current.Name == "caches")
            {
                break;
            }
        }
        return false;
    }

    internal Task<Hit?> ReadAsync(CancellationToken token) => Task.Run<Hit?>(() =>
    {
        try
        {
            var info = new FileInfo(file);
            if (!info.Exists || Redirected() || info.Length is <= SHA256.HashSizeInBytes or > MAX_BYTES ||
                info.Attributes.HasFlag(FileAttributes.ReparsePoint))
            {
                return null;
            }
            using var input = info.Open(FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
            var data = new byte[(int)info.Length];
            input.ReadExactly(data);
            token.ThrowIfCancellationRequested();
            var body = data.AsSpan(SHA256.HashSizeInBytes);
            if (!data.AsSpan(0, SHA256.HashSizeInBytes).SequenceEqual(SHA256.HashData(body)) ||
                JsonSerializer.Deserialize<Entry>(body, options) is not { Segments: not null, Boundaries: not null, Peaks: not null } entry ||
                entry.Key != key || entry.Coverage is null || !entry.Coverage.Covers(range) ||
                entry.Segments.Any(s => s is null || s.StartSample < range.StartSample ||
                    s.EndSample > range.EndSample || s.EndSample <= s.StartSample || s.Slot < 0 || s.Slot >= entry.Coverage.Slots || s.Score is < 0 or > 1) ||
                entry.Peaks.Concat(entry.Boundaries).Any(p => p is null || p.Sample < range.StartSample ||
                    p.Sample > range.EndSample || p.Slot < 0 || !Enum.IsDefined(p.Kind) || p.Score is < 0 or > 1))
            {
                return null;
            }
            return new Hit(new(model, range, entry.Segments, entry.Boundaries) { GenerationPeaks = entry.Peaks },
                entry.Coverage);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException)
        {
            Trace.TraceWarning("Skipping unreadable speaker timing cache: {0}", error.GetType().Name);
            return null;
        }
    }, token);

    internal Task WriteAsync(KoumoriAnalysisResult result, SpeakerFrameCoverage coverage, CancellationToken token) => Task.Run(async () =>
    {
        if (result.Range != range || result.ModelId != model || !coverage.Covers(range))
        {
            return;
        }
        try
        {
            if (Redirected())
            {
                return;
            }
            var entry = new Entry(key, result.Segments.ToArray(), result.Boundaries.ToArray(), result.GenerationPeaks.ToArray(), coverage);
            var body = JsonSerializer.SerializeToUtf8Bytes(entry, options);
            if (body.Length > MAX_BYTES - SHA256.HashSizeInBytes)
            {
                return;
            }
            token.ThrowIfCancellationRequested();
            var data = new byte[SHA256.HashSizeInBytes + body.Length];
            SHA256.HashData(body, data);
            body.CopyTo(data, SHA256.HashSizeInBytes);
            await McpSettingsFile.WritePrivateFileAsync(file, data, token).ConfigureAwait(false);
            foreach (var old in new DirectoryInfo(directory).EnumerateFiles("*" + EXTENSION)
                         .Where(f => f.Name.Length == key.Length + EXTENSION.Length &&
                             !f.Attributes.HasFlag(FileAttributes.ReparsePoint) &&
                             f.Name.AsSpan(0, key.Length).IndexOfAnyExcept("0123456789ABCDEF") < 0)
                         .OrderByDescending(f => f.LastWriteTimeUtc).Skip(MAX_ENTRIES))
            {
                token.ThrowIfCancellationRequested();
                old.Delete();
            }
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException)
        {
            Trace.TraceWarning("Could not retain speaker timing cache: {0}", error.GetType().Name);
        }
    }, token);
}
