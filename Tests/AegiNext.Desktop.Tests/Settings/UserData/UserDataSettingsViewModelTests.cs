using System.Collections.Immutable;
using AegiNext.Desktop.I18n;
using AegiNext.Desktop.Settings.UserData;

namespace AegiNext.Desktop.Tests.Settings.UserData;

public sealed class UserDataSettingsViewModelTests
{
    [Fact]
    public async Task PartialCleanupShowsTheActualResultAndKeepsRemainingCacheAvailable()
    {
        using var model = new UserDataSettingsViewModel();
        var scans = 0;
        model.Attach("sample", _ =>
        {
            var bytes = ++scans == 1 ? 500 : 100;
            return Task.FromResult(new UserDataUsageSnapshot(
                ImmutableDictionary<UserDataCategory, long>.Empty.Add(UserDataCategory.CACHE, bytes), scans == 1));
        }, (_, _, _) => Task.FromResult<(long, int)?>((400, 1)));

        model.SetActive(true);
        await model.Completion;
        Assert.Equal(Localization.Get("Settings.UserDataIncomplete"), model.Error);
        model.ClearCacheCommand.Execute(null);
        await model.Completion;
        Assert.Equal("100 B", model.CacheSize);
        Assert.True(model.ClearCacheCommand.CanExecute(null));
        Assert.Null(model.Error);
        Assert.Equal(Localization.Format("Settings.UserDataPartial", "400 B", 1), model.Status);
    }

    [Fact]
    public async Task AFailedRescanAfterCleanupKeepsTheCleanupResultAndIdentifiesTheFailedStep()
    {
        using var model = new UserDataSettingsViewModel();
        var scans = 0;
        model.Attach("sample", _ => ++scans switch
        {
            1 => Task.FromResult(new UserDataUsageSnapshot(
                ImmutableDictionary<UserDataCategory, long>.Empty.Add(UserDataCategory.CACHE, 500), false)),
            2 => throw new IOException(),
            _ => Task.FromResult(UserDataUsageSnapshot.Empty)
        }, (_, _, _) => Task.FromResult<(long, int)?>((500, 0)));
        model.SetActive(true);
        await model.Completion;
        model.ClearCacheCommand.Execute(null);
        await model.Completion;
        Assert.Equal(Localization.Get("Settings.UserDataScanFailed"), model.Error);
        Assert.Contains("500 B", model.Status);
        Assert.False(model.ClearCacheCommand.CanExecute(null));

        model.RefreshCommand.Execute(null);
        await model.Completion;
        Assert.Null(model.Error);
        Assert.Null(model.Status);
        Assert.Equal("0 B", model.CacheSize);
    }

    [Fact]
    public async Task ActivatingScansOnceAndRefreshLanguagePreservesTheSnapshot()
    {
        using var model = new UserDataSettingsViewModel();
        var scans = 0;
        var snapshot = new TaskCompletionSource<UserDataUsageSnapshot>(TaskCreationOptions.RunContinuationsAsynchronously);
        model.Attach("sample", _ =>
        {
            scans++;
            return snapshot.Task;
        }, (_, _, _) => throw new InvalidOperationException());
        Assert.Equal(0, scans);
        model.SetActive(true);
        Assert.True(model.IsLoading);
        Assert.False(model.RefreshCommand.CanExecute(null));
        Assert.False(model.ClearCacheCommand.CanExecute(null));
        model.SetActive(true);
        model.RefreshCommand.Execute(null);
        snapshot.SetResult(new(new Dictionary<UserDataCategory, long>
        {
            [UserDataCategory.SPEECH_MODELS] = 4_999_999_000L,
            [UserDataCategory.CACHE] = 1_000L
        }.ToImmutableDictionary(), false));
        await model.Completion;
        model.RefreshLanguage();

        Assert.Equal(1, scans);
        Assert.False(model.IsBusy);
        Assert.True(model.ClearCacheCommand.CanExecute(null));
        Assert.Equal(8, model.Rows.Count);
        Assert.Equal(5_000_000_000L, model.Rows.Sum(row => row.Bytes));
        Assert.Equal(UserDataCategory.SPEECH_MODELS, model.Rows[0].Category);
        Assert.Equal(UserDataCategory.CACHE, model.Rows[1].Category);
        Assert.Equal("5 GB", model.TotalSize);
        Assert.Equal("1 KB", model.CacheSize);
    }

    [Fact]
    public async Task LeavingAndReturningDiscardsStaleResultsEvenIfTheOldScanIgnoresCancellation()
    {
        using var model = new UserDataSettingsViewModel();
        var first = new TaskCompletionSource<UserDataUsageSnapshot>(TaskCreationOptions.RunContinuationsAsynchronously);
        var token = CancellationToken.None;
        var scans = 0;
        model.Attach("sample", current =>
        {
            if (++scans == 1)
            {
                token = current;
                return first.Task;
            }
            return Task.FromResult(UserDataUsageSnapshot.Empty);
        }, (_, _, _) => throw new InvalidOperationException());

        model.SetActive(true);
        model.SetActive(false);
        Assert.True(token.IsCancellationRequested);
        model.SetActive(true);
        first.SetResult(new(new Dictionary<UserDataCategory, long> { [UserDataCategory.CACHE] = 30 }.ToImmutableDictionary(), false));
        await model.Completion;
        Assert.Equal(2, scans);
        Assert.Equal("0 B", model.TotalSize);
        Assert.False(model.ClearCacheCommand.CanExecute(null));
        Assert.All(model.Rows, row => Assert.Equal(0, row.Bytes));
    }
}
