using System.Diagnostics;
using System.Text.Json;
using AegiNext.Desktop.Editing;

namespace AegiNext.Desktop.Settings.AudioAnalysis;

internal sealed class TimelineAudioTrackHeightStore : IDisposable
{
    private const int MAXIMUM_FILE_BYTES = 1024;
    private static readonly TimeSpan saveDelay = TimeSpan.FromMilliseconds(400);
    private readonly Lock gate = new();
    private readonly string directory;
    private readonly string path;
    private readonly Timer saveTimer;
    private TimelineAudioTrackHeights current;
    private TimelineAudioTrackHeights saved;
    private long lastChange;
    private bool disposed;

    internal TimelineAudioTrackHeightStore(string directory)
    {
        this.directory = directory;
        path = Path.Combine(directory, "timeline-audio-track-heights.json");
        current = saved = Read();
        saveTimer = new(_ => SaveWhenIdle());
    }

    internal event EventHandler? Changed;

    internal TimelineAudioTrackHeights Current
    {
        get
        {
            lock (gate)
            {
                return current;
            }
        }
    }

    internal void SetHeight(TimelineAudioTrack track, double height)
    {
        if (!TimelineAudioTrackHeights.IsValidHeight(height))
        {
            throw new ArgumentOutOfRangeException(nameof(height));
        }

        lock (gate)
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            if (current.HeightFor(track).Equals(height))
            {
                return;
            }

            current = current.WithHeight(track, height);
            lastChange = Stopwatch.GetTimestamp();
            saveTimer.Change(saveDelay, Timeout.InfiniteTimeSpan);
        }

        Changed?.Invoke(this, EventArgs.Empty);
    }

    public void Dispose()
    {
        lock (gate)
        {
            if (disposed)
            {
                return;
            }

            disposed = true;
            saveTimer.Dispose();
            Save();
            Changed = null;
        }
    }

    private TimelineAudioTrackHeights Read()
    {
        try
        {
            if (File.Exists(path))
            {
                using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
                if (stream.Length <= MAXIMUM_FILE_BYTES &&
                    JsonSerializer.Deserialize<TimelineAudioTrackHeights>(stream) is { IsValid: true } heights)
                {
                    return heights;
                }
            }
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException)
        {
            Trace.TraceWarning("Could not read timeline audio track heights: {0}", error.Message);
        }

        return new();
    }

    private void SaveWhenIdle()
    {
        lock (gate)
        {
            if (disposed)
            {
                return;
            }

            var remaining = saveDelay - Stopwatch.GetElapsedTime(lastChange);
            if (remaining > TimeSpan.Zero)
            {
                saveTimer.Change(remaining, Timeout.InfiniteTimeSpan);
                return;
            }

            Save();
        }
    }

    private void Save()
    {
        if (current == saved)
        {
            return;
        }

        var temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            Directory.CreateDirectory(directory);
            try
            {
                File.WriteAllBytes(temporary, JsonSerializer.SerializeToUtf8Bytes(current));
                File.Move(temporary, path, overwrite: true);
                saved = current;
            }
            finally
            {
                File.Delete(temporary);
            }
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            Trace.TraceWarning("Could not save timeline audio track heights: {0}", error.Message);
        }
    }
}
