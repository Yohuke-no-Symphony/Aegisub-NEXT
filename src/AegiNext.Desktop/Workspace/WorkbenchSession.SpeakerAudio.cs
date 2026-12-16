using AegiNext.Application.Speakers;
using AegiNext.Core.Projects;
using AegiNext.Core.Timing;
using AegiNext.Desktop.Automation;
using AegiNext.Desktop.I18n;
using AegiNext.Desktop.Settings.Speakers;
using AegiNext.Desktop.Speech;
using AegiNext.Mcp.Protocol;
using AegiNext.Media.Probing;
using Avalonia.Threading;

namespace AegiNext.Desktop.Workspace;

internal sealed partial class WorkbenchSession
{
    private CancellationTokenSource? speakerAuditionCancellation;
    private CancellationTokenSource? targetPlaybackCancellation;
    private Task speakerAuditionCompletion = Task.CompletedTask;

    internal Task WriteSpeakerAudioAsync(Guid resultId, Guid turnId, bool target, string path, CancellationToken token)
    {
        var turn = FindSpeakerTurn(GetSpeakerPreview(resultId), turnId);
        if (target && !turn.HasTargetAudio)
        {
            throw new McpOperationException("speaker_audio_unavailable", Localization.Get("Speaker.AudioUnavailable"));
        }
        return speakerAudio!.WriteExcerptAsync(turn.SourceIndex, target, path, token);
    }

    internal Task PlaySpeakerTurnAsync(Guid resultId, Guid turnId, bool target, CancellationToken cancellationToken = default)
    {
        var turn = FindSpeakerTurn(GetSpeakerPreview(resultId), turnId);
        speakerAuditionCancellation?.Cancel();
        var previous = speakerAuditionCompletion;
        var lifetime = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, ProjectOperationsToken);
        speakerAuditionCancellation = lifetime;
        speakerAuditionCompletion = PlaySpeakerTurnCoreAsync(previous, lifetime, resultId, turn, target);
        return speakerAuditionCompletion;
    }

    private async Task PlaySpeakerTurnCoreAsync(Task previous, CancellationTokenSource lifetime, Guid resultId,
        SpeakerTurnPreview turn, bool target)
    {
        try
        {
            await previous.ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing | ConfigureAwaitOptions.ContinueOnCapturedContext);
            var token = lifetime.Token;
            token.ThrowIfCancellationRequested();
            if (!target && (controller.Snapshot.Start ?? MediaTime.Zero) == speakerSource!.Binding.MediaOrigin)
            {
                await AuditionMcpRangeAsync(turn.Start, turn.End, token);
                return;
            }
            await controller.PauseAsync();
            targetPlaybackCancellation = lifetime;
            using var scratch = new McpMediaArtifactBatch(ScratchDirectory);
            var wav = scratch.Stage("speaker.wav");
            await WriteSpeakerAudioAsync(resultId, turn.Id, target, wav, token);
            GetSpeakerPreview(resultId);
            var duration = new MediaTime(new SpeakerWaveFile(wav).SampleCount, SpeakerWaveFile.SAMPLE_RATE);
            await SpeakerVoiceLibraryService.PlayFileAsync(wav, duration, ViewModel.Preview.IsMuted ? 0 : preferences.Volume, token);
        }
        catch (OperationCanceledException) when (lifetime.IsCancellationRequested)
        {
        }
        finally
        {
            if (ReferenceEquals(speakerAuditionCancellation, lifetime))
            {
                speakerAuditionCancellation = null;
            }
            if (ReferenceEquals(targetPlaybackCancellation, lifetime))
            {
                targetPlaybackCancellation = null;
            }
            lifetime.Dispose();
        }
    }

    internal async Task PauseForSpeakerLibraryAuditionAsync()
    {
        speakerAuditionCancellation?.Cancel();
        await speakerAuditionCompletion.ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing | ConfigureAwaitOptions.ContinueOnCapturedContext);
        await controller.PauseAsync();
    }

    internal async Task<ProjectSpeaker> RegisterSpeakerRangeSampleAsync(string name, Guid? profileId, MediaTimeRange range,
        CancellationToken cancellationToken = default, bool requireExistingProfile = false)
    {
        using var lifetime = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, ProjectOperationsToken);
        var token = lifetime.Token;
        var source = CaptureMcpMediaSource();
        if (range.Start < MediaTime.Zero || range.End > source.Duration)
        {
            throw new ArgumentOutOfRangeException(nameof(range));
        }
        SpeakerVoiceLibraryService.ValidateSampleDuration(range.Duration);
        await applicationContext.Initialization.WaitAsync(token);
        var (speaker, requireExisting) = ResolveVoiceRegistration(name, profileId, requireExistingProfile);
        using var scratch = new McpMediaArtifactBatch(ScratchDirectory);
        var path = scratch.Stage("reference.wav");
        var excerpt = range.Duration > new MediaTime(30) ? new MediaTimeRange(range.Start, range.Start + new MediaTime(30)) : range;
        await McpMediaTools.WriteWavAsync(MediaToolchain.ResolveFfmpeg(), source, excerpt, path, true, token);
        VerifyMcpMediaSource(source);
        var origin = new SpeakerVoiceOrigin(SpeakerVoiceOriginKind.RANGE, Path.GetFileName(source.SourcePath), excerpt.Start, excerpt.End);
        return await applicationContext.VoiceLibrary.RegisterNormalizedAsync(speaker, path, origin, requireExisting, token);
    }

    internal async Task<ProjectSpeaker> RegisterSpeakerSampleAsync(string name, Guid? profileId, Guid? turnId, string? audioPath,
        CancellationToken cancellationToken = default, bool requireExistingProfile = false)
    {
        if (turnId.HasValue == !string.IsNullOrWhiteSpace(audioPath))
        {
            throw new ArgumentException(Localization.Get("Speaker.ChooseSample"));
        }
        using var lifetime = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, ProjectOperationsToken);
        var token = lifetime.Token;
        await applicationContext.Initialization.WaitAsync(token);
        if (!string.IsNullOrWhiteSpace(audioPath))
        {
            var (fileSpeaker, fileRequiresRole) = ResolveVoiceRegistration(name, profileId, requireExistingProfile);
            return await applicationContext.VoiceLibrary.RegisterFileAsync(fileSpeaker, audioPath, fileRequiresRole, token);
        }

        var preview = GetSpeakerPreview();
        var turn = FindSpeakerTurn(preview, turnId!.Value);
        if (turn.IsOverlap)
        {
            throw new InvalidDataException(Localization.Get("Speaker.SoloSample"));
        }

        SpeakerVoiceLibraryService.ValidateSampleDuration(turn.End - turn.Start);
        var (speaker, requireExisting) = ResolveVoiceRegistration(name, profileId, requireExistingProfile,
            turn.SpeakerId == Guid.Empty ? null : turn.SpeakerId);
        var source = speakerSource!;
        using var scratch = new McpMediaArtifactBatch(ScratchDirectory);
        var path = scratch.Stage("reference.wav");
        var end = turn.End < turn.Start + new MediaTime(30) ? turn.End : turn.Start + new MediaTime(30);
        await McpMediaTools.WriteWavAsync(MediaToolchain.ResolveFfmpeg(), source, new(turn.Start, end), path, true, token);
        GetSpeakerPreview(preview.ResultId);
        var origin = new SpeakerVoiceOrigin(SpeakerVoiceOriginKind.UTTERANCE, Path.GetFileName(source.SourcePath), turn.Start, end);
        var saved = await applicationContext.VoiceLibrary.RegisterNormalizedAsync(speaker, path, origin, requireExisting, token);
        if (SpeakerPreview is { } current && current.ResultId == preview.ResultId)
        {
            var savedLines = DocumentSnapshot.Subtitles.Select(line => line.Id).ToHashSet();
            var revised = current.Turns.Select(item =>
            {
                var sameGroup = turn.GroupId.HasValue && item.GroupId == turn.GroupId;
                if ((item.Id != turn.Id && (!sameGroup || !item.CanAssignGroup(saved.Id))) || savedLines.Contains(item.Id))
                {
                    return item;
                }
                return item with { SpeakerId = saved.Id, SuggestedSpeakerId = null, VoiceMatchScore = null,
                    HasTargetAudio = (item.SuggestedSpeakerId ?? item.SpeakerId) == saved.Id && item.HasTargetAudio };
            }).ToArray();
            SpeakerPreview = current with
            {
                Speakers = current.Speakers.Where(role => role.Id != saved.Id &&
                    (role.Id != turn.SpeakerId || revised.Any(item => item.SpeakerId == role.Id))).Append(saved).ToArray(),
                Turns = revised
            };
            SpeakerPreviewChanged?.Invoke(this, EventArgs.Empty);
        }
        return saved;
    }

    private (ProjectSpeaker Speaker, bool RequireExisting) ResolveVoiceRegistration(
        string name, Guid? profileId, bool requireExistingProfile, Guid? suggestedId = null)
    {
        var voices = applicationContext.EffectLibrary.Snapshot.Voices;
        if (profileId is { } existingId)
        {
            if (voices.FirstOrDefault(item => item.Speaker.Id == existingId) is { } voice)
            {
                return (voice.Speaker, true);
            }
            if (!requireExistingProfile && !SpeakerProfiles.Any(speaker => speaker.Id == existingId) &&
                (SpeakerPreview?.Speakers ?? []).Concat(DocumentSnapshot.Speakers).FirstOrDefault(speaker => speaker.Id == existingId) is { } projectSpeaker)
            {
                return (projectSpeaker, false);
            }
            throw new McpOperationException("speaker_not_found", Localization.Get("Speaker.NotFound"));
        }
        var id = suggestedId is { } candidate &&
            !DocumentSnapshot.Speakers.Any(speaker => speaker.Id == candidate) &&
            !voices.Any(voice => voice.Speaker.Id == candidate) ? candidate : Guid.NewGuid();
        return (SpeakerVoiceLibraryService.CreateRole(name, id), requireExistingProfile);
    }

    internal void RefreshSpeakerProfiles()
    {
        var roles = applicationContext.EffectLibrary.Snapshot.Voices.ToArray();
        var current = roles.Select(voice => voice.Speaker).ToArray();
        var package = roles.Any(role => role.ActiveModelId.HasValue)
            ? new SpeakerModelStore(PreferencesStore.DirectoryPath).ReadActive(SpeakerModelKind.EMBEDDING) : null;
        var available = roles.Where(voice => (voice.ActiveModel is not { } model || SpeakerModelCatalog.IsCompatible(model, package))
                && voice.Samples.Any(sample => sample.Duration >= SpeakerVoxLock.MinimumReferenceDuration))
            .Select(voice => voice.Speaker).ToArray();
        if (!SpeakerProfiles.SequenceEqual(current) || !SpeakerAnalysisProfiles.SequenceEqual(available))
        {
            SpeakerProfiles = current;
            SpeakerAnalysisProfiles = available;
            SpeakerPreviewChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    private void OnSpeakerLibraryChanged(object? sender, EventArgs args)
    {
        if (!Dispatcher.UIThread.CheckAccess())
        {
            Dispatcher.UIThread.Post(() => OnSpeakerLibraryChanged(sender, args));
        }
        else if (!closing)
        {
            RefreshSpeakerProfiles();
        }
    }
}
