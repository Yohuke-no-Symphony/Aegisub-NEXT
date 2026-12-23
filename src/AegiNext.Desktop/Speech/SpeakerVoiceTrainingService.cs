using System.Collections.Frozen;
using AegiNext.Application.Speakers;
using AegiNext.Application.Tasks;
using AegiNext.Core.Timing;
using AegiNext.Desktop.I18n;
using AegiNext.Desktop.Settings.Speakers;
using AegiNext.Desktop.Startup;

namespace AegiNext.Desktop.Speech;

internal sealed class SpeakerVoiceTrainingService(DesktopApplicationContext application)
{
    private readonly Lock gate = new();
    private readonly Dictionary<Guid, (AegiTaskHandle Handle, IReadOnlySet<string> Selection)> jobs = [];

    internal static bool IsEligible(SpeakerVoiceClip clip) => SpeakerVoiceTraining.IsEligible(clip);

    internal AegiTaskSnapshot? Status(Guid roleId)
    {
        lock (gate)
        {
            if (!jobs.TryGetValue(roleId, out var job))
            {
                return null;
            }
            var status = job.Handle.Snapshot;
            return status.State == AegiTaskState.Failed && job.Handle.Completion.Exception is { } error
                ? status with { ErrorSummary = error.GetBaseException().Message }
                : status;
        }
    }

    internal IReadOnlySet<string>? SelectedSampleHashes(Guid roleId)
    {
        lock (gate)
        {
            return jobs.TryGetValue(roleId, out var job) ? job.Selection : null;
        }
    }

    internal void Cancel(Guid roleId)
    {
        AegiTaskHandle? handle;
        lock (gate)
        {
            handle = jobs.TryGetValue(roleId, out var job) ? job.Handle : null;
        }
        handle?.RequestCancel();
    }

    internal void Start(SpeakerVoiceProfile role, IReadOnlyList<SpeakerVoiceClip> clips, SpeakerModelPackage package)
    {
        var selection = clips.Select(clip => clip.Sha256).ToFrozenSet(StringComparer.Ordinal);
        var frozen = role.Samples.Where(clip => selection.Contains(clip.Sha256) && IsEligible(clip)).ToArray();
        if (frozen.Length == 0 || frozen.Length != selection.Count)
        {
            throw new InvalidOperationException(Localization.Get("Speaker.SampleLength"));
        }
        lock (gate)
        {
            var id = role.Speaker.Id;
            if (jobs.TryGetValue(id, out var job) && !job.Handle.Snapshot.IsFinished)
            {
                throw new InvalidOperationException(Localization.Get("VoiceTraining.Busy"));
            }
            var handle = application.Tasks.Submit(new SpeakerVoiceTrainingTask(application, role, frozen, package));
            jobs[id] = (handle, selection);
            _ = handle.Completion.ContinueWith(task => _ = task.Exception, CancellationToken.None,
                TaskContinuationOptions.OnlyOnFaulted | TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
        }
    }
}
