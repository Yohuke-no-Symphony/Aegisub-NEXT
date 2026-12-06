using AegiNext.Core.Projects;
using AegiNext.Core.Timing;
using AegiNext.Desktop.Controls;
using AegiNext.Desktop.I18n;
using AegiNext.Desktop.Shortcuts;
using AegiNext.Desktop.Workspace.Diagnostics;
using AegiNext.Media.Playback;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;

namespace AegiNext.Desktop.Ui.Tests;

public sealed class InvalidAnimationDraftUiTests
{
    [AvaloniaFact]
    public async Task LostFocusRestoresInvalidInputAndWarnsOnceWithoutRecapturingFocus()
    {
        await using var context = new MainWindowTestContext();
        await context.OpenMediaAsync();
        await UiTestActions.CreateSubtitleAsync(context);
        var input = UiTestActions.PropertyInput(context.Window, AnimationProperty.OPACITY);
        var original = input.RawText;
        var snapshot = context.Session.DocumentSnapshot;
        var lastLogged = context.Session.Journal.Entries.LastOrDefault()?.Sequence ?? 0;
        try
        {
            input.BringIntoView();
            context.Window.UpdateLayout();
            var text = Assert.Single(input.GetVisualDescendants().OfType<TextBox>());
            Assert.True(text.Focus());
            UiTestActions.Press(context.Window, Key.A, RawInputModifiers.Control);
            context.Window.KeyTextInput("illegal");
            Assert.Equal("illegal", input.RawText);
            var other = UiTestActions.Find<NumericDraftInput>(context.Window, "RotationInput");
            Assert.True(other.FocusInput());
            Dispatcher.UIThread.RunJobs();

            Assert.Equal(original, input.RawText);
            Assert.Equal(original, text.Text);
            for (var index = 0; index < 10; index++)
            {
                context.ViewModel.Effects.CommitDrafts();
                Dispatcher.UIThread.RunJobs();
            }

            Assert.False(text.IsFocused);
            Assert.True(other.IsKeyboardFocusWithin);
            Assert.Null(context.ViewModel.Effects.ValidationError);
            Assert.Same(snapshot, context.Session.DocumentSnapshot);
            Assert.False(context.Session.HasProjectDrafts);
            var entries = context.Session.Journal.Entries.Where(entry => entry.Sequence > lastLogged);
            Assert.DoesNotContain(entries, entry => entry.Level == WorkbenchLogLevel.ERROR);
            Assert.Single(entries, entry => entry.Level == WorkbenchLogLevel.WARNING &&
                entry.Message == Localization.Get("Workbench.EffectNumericInputRestored"));
        }
        finally
        {
            context.ViewModel.Effects.RestoreField("OpacityInput");
            context.ViewModel.Effects.RestoreField("RotationInput");
            context.Session.TryCommitDrafts(false);
        }
    }

    [AvaloniaFact]
    public async Task PlaybackAndSeekRecoverAnInvalidKeyframeDraftAndLeaveBothKeysUnchanged()
    {
        await using var context = new MainWindowTestContext();
        await context.OpenMediaAsync();
        await UiTestActions.CreateSubtitleAsync(context);
        var session = context.Session;
        var id = session.SelectedLayer!.Id;
        session.Editor.SetKeyframe(id, AnimationProperty.OPACITY, new(new(1), 0.25));
        session.Editor.SetKeyframe(id, AnimationProperty.OPACITY, new(new(3), 0.75));
        Assert.True(session.SelectKeyframe(new(id, AnimationProperty.OPACITY, new(1), new(1))));
        var source = session.DocumentSnapshot;
        var input = UiTestActions.PropertyInput(context.Window, AnimationProperty.OPACITY);
        input.BringIntoView();
        context.Window.UpdateLayout();
        var text = Assert.Single(input.GetVisualDescendants().OfType<TextBox>());
        Assert.True(text.Focus());
        text.Text = "invalid";
        Dispatcher.UIThread.RunJobs();
        Assert.Equal("invalid", input.RawText);
        Assert.Equal(new MediaTime(1), session.SceneEditing.DraftTarget!.LocalTime);
        await session.ExecuteCommandAsync(WorkbenchCommand.PLAY_PAUSE);
        Assert.Equal(VideoPlaybackState.PLAYING, context.Controller.Snapshot.State);
        await session.SeekFromUserAsync(new(3));
        Assert.Null(session.SceneEditing.DraftTarget);
        Assert.False(session.HasProjectDrafts);
        Assert.Same(source, session.DocumentSnapshot);
        Assert.Equal(0.75m, input.Value);
        var keys = session.SelectedLayer!.Tracks.Single(track => track.Property == AnimationProperty.OPACITY).Keyframes;
        Assert.Equal(0.25, keys[0].Value.Scalar);
        Assert.Equal(0.75, keys[1].Value.Scalar);
    }
}
