using AegiNext.Application.Speakers;
using AegiNext.Core.Projects;
using AegiNext.Core.Timing;
using AegiNext.Desktop.Automation;
using AegiNext.Desktop.I18n;
using AegiNext.Desktop.Startup;
using AegiNext.Media.Audio;
using AegiNext.Media.Probing;
using AegiNext.Media.Processes;

namespace AegiNext.Desktop.Speech;

internal sealed class SpeakerVoiceLibraryService(DesktopApplicationContext context)
{
    internal static IReadOnlyList<string> SpeakerColors { get; } = Array.AsReadOnly<string>(
        ["#6C9BDD", "#E09A66", "#62B4A4", "#B193D1", "#D67986", "#A7AA65", "#78AAC0"]);

    internal static string SpeakerColor(uint index) => SpeakerColors[(int)(index % SpeakerColors.Count)];

    internal static ProjectSpeaker CreateRole(string name, Guid? id = null)
    {
        var identity = id ?? Guid.NewGuid();
        var speaker = new ProjectSpeaker { Id = identity, Name = name.Trim(), Color = SpeakerColor((uint)identity.GetHashCode()) };
        speaker.Validate();
        return speaker;
    }

    internal async Task<ProjectSpeaker> CreateRoleAsync(string name, CancellationToken token)
    {
        EnsureWritable();
        var candidate = CreateRole(name);
        ProjectSpeaker? created = null;
        await context.RunEffectLibraryOperationAsync(async () =>
        {
            created = await context.EffectLibrary.TryCreateNamedVoiceAsync(candidate, token);
        }, reportError: false);
        return created ?? throw new InvalidOperationException(Localization.Get("EffectLibrary.VoiceDuplicateRoleName"));
    }

    internal Task RenameRoleAsync(Guid roleId, string name, CancellationToken token)
    {
        EnsureWritable();
        return context.RunEffectLibraryOperationAsync(() => context.EffectLibrary.RenameVoiceAsync(roleId, name, token), reportError: false);
    }

    internal Task SetRoleColorAsync(Guid roleId, string color, CancellationToken token)
    {
        EnsureWritable();
        return context.RunEffectLibraryOperationAsync(() => context.EffectLibrary.SetVoiceColorAsync(roleId, color, token), reportError: false);
    }

    internal async Task<ProjectSpeaker> RegisterFileAsync(ProjectSpeaker speaker, string audioPath, bool requireExisting,
        CancellationToken token)
    {
        using var scratch = new McpMediaArtifactBatch(Path.GetTempPath());
        var normalized = scratch.Stage("reference.wav");
        var arguments = new[] { "-nostdin", "-v", "error", "-xerror", "-protocol_whitelist", "file", "-i", Path.GetFullPath(audioPath),
            "-t", "30", "-map", "0:a:0", "-vn", "-sn", "-dn", "-map_metadata", "-1", "-ac", "1", "-ar", "16000", "-c:a", "pcm_s16le", "-n", normalized };
        var execution = await MediaToolProcess.RunAsync(MediaToolchain.ResolveFfmpeg(), arguments, TimeSpan.FromMinutes(2), 4096, 4096, token);
        if (execution.ExitCode != 0)
        {
            throw new InvalidDataException(Localization.Get("Speaker.SampleInvalid") + " " + execution.StandardError.Trim());
        }
        var origin = new SpeakerVoiceOrigin(SpeakerVoiceOriginKind.FILE, Path.GetFileName(audioPath));
        return await RegisterNormalizedAsync(speaker, normalized, origin, requireExisting, token);
    }

    internal static void ValidateSampleDuration(MediaTime duration)
    {
        if (duration <= new MediaTime(3))
        {
            throw new InvalidDataException(Localization.Get("Speaker.SampleLength"));
        }
    }

    internal async Task<ProjectSpeaker> RegisterNormalizedAsync(ProjectSpeaker speaker, string wavPath, SpeakerVoiceOrigin origin,
        bool requireExisting, CancellationToken token)
    {
        await context.Initialization.WaitAsync(token);
        EnsureWritable();
        var wave = new SpeakerWaveFile(wavPath);
        ValidateSampleDuration(new(wave.SampleCount, SpeakerWaveFile.SAMPLE_RATE));
        ProjectSpeaker? result = null;
        await context.RunEffectLibraryOperationAsync(async () =>
        {
            result = await context.EffectLibrary.RegisterVoiceSampleAsync(speaker, wavPath, origin, requireExisting, token);
        }, reportError: false);
        return result!;
    }

    internal Task RemoveRoleAsync(Guid roleId, CancellationToken token)
    {
        EnsureWritable();
        return context.RunEffectLibraryOperationAsync(() => context.EffectLibrary.RemoveVoiceAsync(roleId, token), reportError: false);
    }

    internal Task RemoveSampleAsync(Guid roleId, string sha256, CancellationToken token)
    {
        EnsureWritable();
        return context.RunEffectLibraryOperationAsync(
            () => context.EffectLibrary.RemoveVoiceSampleAsync(roleId, sha256, token), reportError: false);
    }

    internal async Task AuditionAsync(SpeakerVoiceClip clip, CancellationToken token, MediaTime start = default,
        Action<MediaTime>? reportPosition = null)
    {
        using var scratch = new McpMediaArtifactBatch(Path.GetTempPath());
        var wav = scratch.Stage("reference.wav");
        await File.WriteAllBytesAsync(wav, clip.WavData.AsMemory(), token);
        await PlayFileAsync(wav, clip.Duration, context.Preferences.Volume, token, start, reportPosition);
    }

    internal static async Task PlayFileAsync(string wav, MediaTime duration, float volume, CancellationToken token,
        MediaTime start = default, Action<MediaTime>? reportPosition = null)
    {
        await using var audio = await AudioPlaybackSession.OpenAsync(wav, 0, start, token);
        audio.SetGain(volume);
        await audio.SetPlaybackRangeAsync(new(start, duration));
        await audio.PlayAsync();
        while (!audio.ReachedPlaybackRangeEnd)
        {
            if (audio.Error is { } error)
            {
                throw error;
            }
            reportPosition?.Invoke(audio.Position);
            await Task.Delay(30, token);
        }
    }

    private void EnsureWritable()
    {
        if (context.VoiceLibraryMigrationError is { } error)
        {
            throw new InvalidOperationException(Localization.Format("EffectLibrary.VoiceMigrationFailed", error.Message), error);
        }
    }
}
