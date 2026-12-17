using System.Net;
using AegiNext.Application.Tasks;
using AegiNext.Desktop.Controls.MessageBox;
using AegiNext.Desktop.I18n;
using AegiNext.Desktop.Settings;
using AegiNext.Desktop.Updates;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;

namespace AegiNext.Desktop.Ui.Tests.Updates;

/// <summary>Verifying the silent policy for application-level update notifications, as well as the window switching and release boundaries.</summary>
public sealed class UpdateWindowCoordinatorUiTests
{
    /// <summary>When the automatic check is disabled, the network query task will not be committed.</summary>
    [AvaloniaFact]
    public async Task DisabledAutomaticChecksNeverQueryTheReleaseSource()
    {
        using var environment = new UiTestEnvironment();
        await using var tasks = new AegiTaskService();
        var source = new UpdateUiReleaseSource((_, _) => Task.FromResult<UpdateRelease?>(CreateRelease()));
        await using var service = new UpdateCheckService(tasks, source, "2026.10.11");
        using var coordinator = new UpdateWindowCoordinator(service, () => new() { AutoCheckUpdates = false });
        var owner = new Window();
        try
        {
            owner.Show();
            coordinator.SetOwner(owner);
            await coordinator.CheckAutomaticallyAsync(new(environment.DirectoryPath));
            Dispatcher.UIThread.RunJobs();

            Assert.Equal(0, source.CallCount);
            Assert.Empty(tasks.GetSnapshots());
            Assert.Null(coordinator.CurrentWindow);
        }
        finally
        {
            coordinator.Dispose();
            owner.Close();
        }
    }

    /// <summary>Automatic checks failed, and no new versions were found. The system remained silent. Automatic checks were also skipped on that day. Manual checks still generate feedback.</summary>
    [AvaloniaTheory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AutomaticNoUpdateAndFailureStaySilentWhileManualChecksReportTheResult(bool fail)
    {
        using var environment = new UiTestEnvironment();
        await using var tasks = new AegiTaskService();
        var source = new UpdateUiReleaseSource((_, _) => fail
            ? Task.FromException<UpdateRelease?>(new IOException("Offline fixture"))
            : Task.FromResult<UpdateRelease?>(null));
        var clock = new ManualPlaybackTimeProvider();
        await using var service = new UpdateCheckService(tasks, source, "2026.10.11");
        using var coordinator = new UpdateWindowCoordinator(service, () => new() { AutoCheckUpdates = true });
        var owner = new Window();
        try
        {
            owner.Show();
            coordinator.SetOwner(owner);
            await coordinator.CheckAutomaticallyAsync(new(environment.DirectoryPath, clock));
            Dispatcher.UIThread.RunJobs();
            Assert.Null(coordinator.CurrentWindow);
            Assert.Empty(owner.OwnedWindows);

            await coordinator.CheckAutomaticallyAsync(new(environment.DirectoryPath, clock));
            Assert.Equal(1, source.CallCount);
            Assert.Single(tasks.GetSnapshots());

            await coordinator.CheckManuallyAsync();
            await AssertManualResultAsync(owner, coordinator, fail);
            Assert.Equal(2, source.CallCount);
        }
        finally
        {
            coordinator.Dispose();
            owner.Close();
        }
    }

    /// <summary>The manual addition of incomplete automatic queries resulted in a shared request, but no updates or failure notifications were received.</summary>
    [AvaloniaTheory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ManualCheckJoiningAnAutomaticQueryPromotesItsNoUpdateOrFailureFeedback(bool fail)
    {
        using var environment = new UiTestEnvironment();
        await using var tasks = new AegiTaskService();
        var finish = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var source = new UpdateUiReleaseSource(async (_, token) =>
        {
            await finish.Task.WaitAsync(token);
            if (fail)
            {
                throw new IOException("Offline fixture");
            }
            return null;
        });
        await using var service = new UpdateCheckService(tasks, source, "2026.10.11");
        using var coordinator = new UpdateWindowCoordinator(service, () => new() { AutoCheckUpdates = true });
        var owner = new Window();
        try
        {
            owner.Show();
            coordinator.SetOwner(owner);
            var automatic = coordinator.CheckAutomaticallyAsync(new(environment.DirectoryPath));
            await source.Started.Task.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
            var manual = coordinator.CheckManuallyAsync();
            Assert.Null(coordinator.CurrentWindow);
            finish.TrySetResult();
            await Task.WhenAll(automatic, manual);
            await AssertManualResultAsync(owner, coordinator, fail);
            Assert.Equal(1, source.CallCount);
        }
        finally
        {
            finish.TrySetCanceled();
            coordinator.Dispose();
            owner.Close();
        }
    }

    [AvaloniaFact]
    public async Task RetryingAnOwnedFailureShowsTheSuccessfulResult()
    {
        using var environment = new UiTestEnvironment();
        await using var tasks = new AegiTaskService();
        var shouldFail = true;
        var source = new UpdateUiReleaseSource((_, _) => shouldFail
            ? Task.FromException<UpdateRelease?>(new IOException("Offline fixture"))
            : Task.FromResult<UpdateRelease?>(CreateRelease()));
        await using var service = new UpdateCheckService(tasks, source, "2026.10.11");
        using var coordinator = new UpdateWindowCoordinator(service, () => new());
        var owner = new Window();
        try
        {
            owner.Show();
            coordinator.SetOwner(owner);
            await coordinator.CheckManuallyAsync();
            var failure = await UiTestActions.WaitForMessageBoxAsync(owner);
            Assert.Equal(Localization.Get("Updates.Retry"), UiTestActions.Find<Button>(failure, "MessageBoxOkButton").Content);
            shouldFail = false;
            UiTestActions.Click(failure, "MessageBoxOkButton");
            await WaitUntilAsync(() => coordinator.CurrentWindow is not null);
            Assert.True(Assert.IsType<UpdateCheckWindow>(Assert.Single(owner.OwnedWindows)).ViewModel.HasRelease);
            Assert.Equal(2, source.CallCount);
        }
        finally
        {
            coordinator.Dispose();
            owner.Close();
        }
    }

    [AvaloniaTheory]
    [InlineData("zh-CN")]
    [InlineData("en-US")]
    [InlineData("ja-JP")]
    public async Task ManifestFailureShowsLocalizedErrorAndOpensPublicReleases(string language)
    {
        using var environment = new UiTestEnvironment();
        await using var tasks = new AegiTaskService();
        var source = new UpdateUiReleaseSource((_, _) => Task.FromException<UpdateRelease?>(
            new HttpRequestException("Manifest unavailable", null, HttpStatusCode.NotFound)));
        await using var service = new UpdateCheckService(tasks, source, "2026.10.11");
        var launched = new TaskCompletionSource<Uri>(TaskCreationOptions.RunContinuationsAsynchronously);
        using var coordinator = new UpdateWindowCoordinator(service, () => new(), uri =>
        {
            launched.TrySetResult(uri);
            return Task.FromResult(true);
        });
        var owner = new Window();
        try
        {
            owner.Show();
            coordinator.SetOwner(owner);
            await coordinator.CheckManuallyAsync();
            var failure = await UiTestActions.WaitForMessageBoxAsync(owner);
            Localization.SetLanguage(language);
            Assert.Equal(Localization.Get("Updates.CheckFailed"),
                UiTestActions.Find<SelectableTextBlock>(failure, "MessageBoxMessage").Text);
            Assert.True(UiTestActions.Find<Button>(failure, "MessageBoxThirdButton").IsVisible);
            Assert.Equal(Localization.Get("Updates.OpenRelease"), UiTestActions.Find<Button>(failure, "MessageBoxThirdButton").Content);
            UiTestActions.Click(failure, "MessageBoxThirdButton");
            var uri = await launched.Task.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
            Assert.Equal("https://github.com/Yohuke-no-Symphony/Aegisub-NEXT/releases", uri.AbsoluteUri);
            Assert.Empty(owner.OwnedWindows);
        }
        finally
        {
            coordinator.Dispose();
            owner.Close();
        }
    }

    /// <summary>Concurrent manual requests share the same query. As indicated above, reopening will only activate the original window.</summary>
    [AvaloniaFact]
    public async Task RepeatedManualChecksShareTheRequestAndKeepOneRegisteredWindow()
    {
        using var environment = new UiTestEnvironment();
        await using var tasks = new AegiTaskService();
        var result = new TaskCompletionSource<UpdateRelease?>(TaskCreationOptions.RunContinuationsAsynchronously);
        var source = new UpdateUiReleaseSource((_, token) => result.Task.WaitAsync(token));
        await using var service = new UpdateCheckService(tasks, source, "2026.10.11");
        using var coordinator = new UpdateWindowCoordinator(service, () => new());
        var registrations = new List<Window>();
        var owner = new Window();
        try
        {
            owner.Show();
            coordinator.SetOwner(owner, registrations.Add);
            var first = coordinator.CheckManuallyAsync();
            await source.Started.Task.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
            var second = coordinator.CheckManuallyAsync();
            result.TrySetResult(CreateRelease());
            await Task.WhenAll(first, second);
            await WaitUntilAsync(() => coordinator.CurrentWindow is not null);
            var window = Assert.IsType<UpdateCheckWindow>(coordinator.CurrentWindow);
            Assert.Same(window, Assert.Single(owner.OwnedWindows));
            Assert.Same(window, Assert.Single(registrations));
            Assert.Equal(1, source.CallCount);

            await coordinator.CheckManuallyAsync();
            Dispatcher.UIThread.RunJobs();
            Assert.Same(window, coordinator.CurrentWindow);
            Assert.Equal(1, source.CallCount);
            Assert.Single(registrations);
        }
        finally
        {
            result.TrySetCanceled();
            coordinator.Dispose();
            owner.Close();
        }
    }

    /// <summary>New results that become available during the transition period will only be indicated once the next visible window is displayed again.</summary>
    [AvaloniaFact]
    public async Task ResultArrivingDuringOwnerTransitionUsesTheNextVisibleOwner()
    {
        using var environment = new UiTestEnvironment();
        await using var tasks = new AegiTaskService();
        var result = new TaskCompletionSource<UpdateRelease?>(TaskCreationOptions.RunContinuationsAsynchronously);
        var source = new UpdateUiReleaseSource((_, token) => result.Task.WaitAsync(token));
        await using var service = new UpdateCheckService(tasks, source, "2026.10.11");
        using var coordinator = new UpdateWindowCoordinator(service, () => new() { AutoCheckUpdates = true });
        var welcome = new Window();
        var workbench = new Window();
        var registrations = new List<Window>();
        try
        {
            welcome.Show();
            coordinator.SetOwner(welcome);
            var check = coordinator.CheckAutomaticallyAsync(new(environment.DirectoryPath));
            await source.Started.Task.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
            coordinator.BeginOwnerTransition();
            welcome.Hide();
            result.TrySetResult(CreateRelease());
            await check;
            Dispatcher.UIThread.RunJobs();
            Assert.Null(coordinator.CurrentWindow);
            Assert.Empty(welcome.OwnedWindows);

            workbench.Show();
            coordinator.SetOwner(workbench, registrations.Add);
            await WaitUntilAsync(() => coordinator.CurrentWindow is not null);
            var window = Assert.IsType<UpdateCheckWindow>(coordinator.CurrentWindow);
            Assert.Same(window, Assert.Single(workbench.OwnedWindows));
            Assert.Same(window, Assert.Single(registrations));
            Assert.Equal(1, source.CallCount);
        }
        finally
        {
            result.TrySetCanceled();
            coordinator.Dispose();
            welcome.Close();
            workbench.Close();
        }
    }

    /// <summary>The window will no longer display old prompts, and automatic playback will be disabled. However, you can manually access the results to view them again.</summary>
    [AvaloniaFact]
    public async Task OwnerTransitionClosesTheUpdateWithoutReplayingItAndManualCheckReopensTheResult()
    {
        using var environment = new UiTestEnvironment();
        await using var tasks = new AegiTaskService();
        var source = new UpdateUiReleaseSource((_, _) => Task.FromResult<UpdateRelease?>(CreateRelease()));
        await using var service = new UpdateCheckService(tasks, source, "2026.10.11");
        using var coordinator = new UpdateWindowCoordinator(service, () => new() { AutoCheckUpdates = true });
        var firstOwner = new Window();
        var nextOwner = new Window();
        try
        {
            firstOwner.Show();
            coordinator.SetOwner(firstOwner);
            await coordinator.CheckAutomaticallyAsync(new(environment.DirectoryPath));
            await WaitUntilAsync(() => coordinator.CurrentWindow is not null);
            var original = Assert.IsType<UpdateCheckWindow>(coordinator.CurrentWindow);
            coordinator.BeginOwnerTransition();
            Assert.False(original.IsVisible);
            Assert.Null(coordinator.CurrentWindow);
            firstOwner.Close();
            nextOwner.Show();
            coordinator.SetOwner(nextOwner);
            Dispatcher.UIThread.RunJobs();
            Assert.Null(coordinator.CurrentWindow);
            Assert.Empty(nextOwner.OwnedWindows);

            await coordinator.CheckManuallyAsync();
            await WaitUntilAsync(() => coordinator.CurrentWindow is not null);
            var reopened = Assert.IsType<UpdateCheckWindow>(coordinator.CurrentWindow);
            Assert.NotSame(original, reopened);
            Assert.Same(reopened, Assert.Single(nextOwner.OwnedWindows));
            Assert.Equal(1, source.CallCount);
        }
        finally
        {
            coordinator.Dispose();
            firstOwner.Close();
            nextOwner.Close();
        }
    }

    /// <summary>The queries completed after releasing the display coordinator will not create new windows.</summary>
    [AvaloniaFact]
    public async Task DisposedCoordinatorIgnoresAQueryThatCompletesAfterShutdown()
    {
        using var environment = new UiTestEnvironment();
        await using var tasks = new AegiTaskService();
        var result = new TaskCompletionSource<UpdateRelease?>(TaskCreationOptions.RunContinuationsAsynchronously);
        var source = new UpdateUiReleaseSource((_, token) => result.Task.WaitAsync(token));
        await using var service = new UpdateCheckService(tasks, source, "2026.10.11");
        using var coordinator = new UpdateWindowCoordinator(service, () => new() { AutoCheckUpdates = true });
        var owner = new Window();
        try
        {
            owner.Show();
            coordinator.SetOwner(owner);
            var check = coordinator.CheckAutomaticallyAsync(new(environment.DirectoryPath));
            await source.Started.Task.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
            coordinator.Dispose();
            result.TrySetResult(CreateRelease());
            await check;
            Dispatcher.UIThread.RunJobs();

            Assert.Null(coordinator.CurrentWindow);
            Assert.Empty(owner.OwnedWindows);
        }
        finally
        {
            result.TrySetCanceled();
            coordinator.Dispose();
            owner.Close();
        }
    }

    private static UpdateRelease CreateRelease()
    {
        return new(new(2099, 1, 2, 3), "v2099.1.2.3", "Update fixture", "# Update fixture\n\nRelease notes.",
            new("https://github.com/Yohuke-no-Symphony/Aegisub-NEXT/releases/tag/v2099.1.2.3"));
    }

    private static async Task AssertManualResultAsync(Window owner, UpdateWindowCoordinator coordinator, bool fail)
    {
        if (fail)
        {
            var error = await UiTestActions.WaitForMessageBoxAsync(owner);
            Assert.Null(coordinator.CurrentWindow);
            Assert.Equal(Localization.Get("Updates.CheckFailed"), UiTestActions.Find<SelectableTextBlock>(error, "MessageBoxMessage").Text);
            Assert.Equal(Localization.Get("Updates.Close"), UiTestActions.Find<Button>(error, "MessageBoxCancelButton").Content);
            UiTestActions.Click(error, "MessageBoxCancelButton");
            Assert.Empty(owner.OwnedWindows);
            return;
        }

        await WaitUntilAsync(() => coordinator.CurrentWindow is not null);
        var window = Assert.IsType<UpdateCheckWindow>(coordinator.CurrentWindow);
        Assert.Same(window, Assert.Single(owner.OwnedWindows));
        Assert.True(window.IsVisible);
        Assert.False(window.ViewModel.HasRelease);
        Assert.False(window.ViewModel.CanRetry);
        Assert.False(string.IsNullOrWhiteSpace(window.ViewModel.Message));
    }

    private static async Task WaitUntilAsync(Func<bool> condition)
    {
        var deadline = DateTime.UtcNow.AddSeconds(5);
        while (!condition())
        {
            Dispatcher.UIThread.RunJobs();
            Assert.True(DateTime.UtcNow < deadline, "The update window did not appear after the UI scheduling process was completed.");
            await Task.Delay(5, TestContext.Current.CancellationToken);
        }
        Dispatcher.UIThread.RunJobs();
    }
}
