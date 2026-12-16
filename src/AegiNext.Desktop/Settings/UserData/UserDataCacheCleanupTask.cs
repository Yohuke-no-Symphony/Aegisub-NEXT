using System.Security;
using AegiNext.Application.Tasks;
using AegiNext.Desktop.Rendering;
using AegiNext.Desktop.Speech;

namespace AegiNext.Desktop.Settings.UserData;

internal sealed class UserDataCacheCleanupTask(string directory, FontNamePreviewCache previews,
    SpeakerEmbeddingCache embeddings, UserDataCacheKind kind, UserDataUsageSnapshot snapshot)
    : AegiTask<(long DeletedBytes, int FailedCount)>
{
    public override string Name => "Tasks.UserDataCacheCleanup";
    public override IReadOnlyCollection<AegiTaskResource> Resources => [AegiTaskResource.DeferredStoragePath(directory)];

    protected override async Task<(long DeletedBytes, int FailedCount)> ExecuteResultAsync(AegiTaskExecutionContext context)
    {
        context.ReportProgress(new(Name));
        var committed = false;
        long deleted = 0;
        var failures = 0;
        if (kind is UserDataCacheKind.ALL or UserDataCacheKind.FONT_PREVIEWS)
        {
            await ClearAsync(previews.ClearDiskAsync, snapshot.FontPreviews.Count).ConfigureAwait(false);
        }
        if (kind is UserDataCacheKind.ALL or UserDataCacheKind.SPEAKER_EMBEDDINGS)
        {
            await ClearAsync(embeddings.ClearDiskAsync, snapshot.SpeakerEmbeddings.Count).ConfigureAwait(false);
        }
        return (deleted, failures);

        async Task ClearAsync(Func<string, Action, CancellationToken, Task<(long DeletedBytes, int FailedCount)>> clear, int count)
        {
            try
            {
                var result = await clear(directory, EnterCommit, context.CancellationToken).ConfigureAwait(false);
                deleted += result.DeletedBytes;
                failures += result.FailedCount;
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException or SecurityException)
            {
                failures += Math.Max(1, count);
            }
        }

        void EnterCommit()
        {
            if (!committed)
            {
                context.EnterCommit();
                committed = true;
            }
        }
    }
}
