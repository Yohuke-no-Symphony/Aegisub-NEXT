using AegiNext.Application.Speakers;
using AegiNext.Application.Tasks;
using AegiNext.Desktop.Automation;
using AegiNext.Desktop.I18n;
using AegiNext.Desktop.Inference;
using AegiNext.Desktop.Settings.Speakers;
using AegiNext.Desktop.Startup;
using AegiNext.Inference;

namespace AegiNext.Desktop.Speech;

internal sealed class SpeakerVoiceTrainingTask(DesktopApplicationContext application, SpeakerVoiceProfile role,
    SpeakerVoiceClip[] clips, SpeakerModelPackage package) : AegiTask
{
    public override string Name => "VoiceTraining.Task";
    public override string ScopeDisplayName => role.Speaker.Name;
    public override IReadOnlyCollection<AegiTaskResource> Resources => [AegiTaskResource.Named("voice-training:" + role.Speaker.Id)];

    protected override async Task ExecuteAsync(AegiTaskExecutionContext context)
    {
        var token = context.CancellationToken;
        await application.Initialization.WaitAsync(token);
        context.ReportProgress(new(SpeakerInferenceProgress.LOAD_MODELS));
        var model = await Task.Run(() => PrepareAsync(context, token), token);
        context.ReportProgress(new("VoiceTraining.Save"));
        await application.CommitVoiceModelAsync(model, context);
    }

    private async Task<SpeakerVoiceModel> PrepareAsync(AegiTaskExecutionContext context, CancellationToken token)
    {
        var store = new SpeakerModelStore(application.PreferencesStore.DirectoryPath);
        var backend = InferencePreferences.Read(application.PreferencesStore.DirectoryPath, InferenceEngine.Speaker);
        using var lease = store.AcquireEmbedding(package, token);
        using var scratch = new McpMediaArtifactBatch(Path.GetTempPath());
        var directory = scratch.Stage("training");
        var snapshot = await SpeakerVoiceSnapshot.PrepareAsync([new(role.Speaker, [.. clips])],
            package, false, application.SpeakerEmbeddings, directory, token).ConfigureAwait(false);
        var vectors = new Dictionary<string, float[]>(snapshot.Batch.Hits, StringComparer.Ordinal);
        context.ReportProgress(new(SpeakerInferenceProgress.REFERENCES, vectors.Count, clips.Length));
        var missing = snapshot.References.Where(item => !vectors.ContainsKey(item.Sha256!)).ToArray();
        if (missing.Length > 0)
        {
            var models = new SpeakerAnalysisModels(string.Empty, lease.Path, null, null, package.Id);
            var result = await SpeakerWorkerClient.RunAsync(directory, new(models, missing, Training: true, Backend: backend), progress =>
            {
                context.ReportProgress(progress.Stage == SpeakerInferenceProgress.REFERENCES
                    ? new(progress.Stage, vectors.Count + progress.Completed, clips.Length) : progress);
            }, token).ConfigureAwait(false);
            if (result.Computed is { Count: > 0 } computed)
            {
                await snapshot.Cache.WriteAsync(snapshot.Batch, computed, token).ConfigureAwait(false);
                foreach (var (hash, vector) in computed)
                {
                    vectors.Add(hash, vector);
                }
            }
        }

        token.ThrowIfCancellationRequested();
        var invalid = clips.Where(clip => !vectors.ContainsKey(clip.Sha256))
            .Select(clip => clip.Origin is { } origin ? $"{origin.FileName} ({clip.Sha256[..12]})" : clip.Sha256[..12])
            .ToArray();
        if (invalid.Length > 0)
        {
            throw new InvalidDataException(Localization.Format("VoiceTraining.NoSignal", string.Join(", ", invalid)));
        }
        context.ReportProgress(new("VoiceTraining.Build", clips.Length, clips.Length));
        var compatibility = new SpeakerVoiceModelCompatibility(package.Id, package.Files[0].Sha256,
            SpeakerModelCatalog.EmbeddingDimension(package.Id));
        return SpeakerVoiceModel.Create(role.Speaker.Id, checked(role.LastModelVersion + 1), compatibility,
            clips, clips.Select(clip => vectors[clip.Sha256]).ToArray(), SpeakerVoiceModel.Fingerprint(role.Samples));
    }
}
