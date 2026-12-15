using AegiNext.Core.Projects;
using AegiNext.Desktop.Controls;
using AegiNext.Desktop.Controls.Common;
using AegiNext.Desktop.I18n;
using AegiNext.Desktop.Panels.Effects;
using AegiNext.Desktop.Workspace;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Styling;
using Avalonia.Threading;
using Avalonia.VisualTree;

namespace AegiNext.Desktop.Ui.Tests;

/// <summary>Verify the stability of the input for the general properties of the effect, as well as the availability of shared titles and complete property information.</summary>
public sealed class EffectsCommonRowsUiTests
{
    /// <summary>The main transform, synthesis, and mix modes reuse the same row of shells. The width, theme, input names, and field step sizes remain unchanged.</summary>
    [AvaloniaTheory]
    [InlineData(260, "zh-CN", true)]
    [InlineData(650, "en-US", false)]
    public async Task CommonRowsShareTheirShellAndFieldTypographyAndPreserveInputNamesAndSteps(int width, string language, bool dark)
    {
        await using var context = new MainWindowTestContext();
        await context.OpenMediaAsync();
        await UiTestActions.CreateSubtitleAsync(context);
        context.Session.UpdatePreferences(context.Session.Preferences with { Language = language });
        var effects = context.ViewModel.Effects;
        effects.TransformExpanded = true;
        effects.CompositeExpanded = true;
        using var view = new EffectsPanelView(effects, context.Session);
        var host = new Window { Width = width, Height = 1000, Content = view, RequestedThemeVariant = dark ? ThemeVariant.Dark : ThemeVariant.Light };
        host.Show();
        try
        {
            Flush(host);
            var source = context.Session.DocumentSnapshot;
            var blend = UiTestActions.Find<ComboBox>(view, "BlendCombo");
            var blendShell = Assert.Single(blend.GetVisualAncestors().OfType<PropertyRowControl>());
            var blendTitle = Assert.Single(blendShell.GetVisualDescendants().OfType<TextBlock>(),
                text => text.IsEffectivelyVisible && text.Text == Localization.Get("Workbench.Blend"));
            foreach (var (name, property, inputName, increment) in new[]
            {
                ("PositionRow", AnimationProperty.POSITION, "PositionInput", 1m),
                ("ScaleRow", AnimationProperty.SCALE, "ScaleInput", 0.01m),
                ("OpacityRow", AnimationProperty.OPACITY, "OpacityInput", 0.05m),
                ("BlurRow", AnimationProperty.BLUR, "BlurInput", 0.5m)
            })
            {
                var row = UiTestActions.Find<AnimationPropertyRowControl>(view, name);
                row.BringIntoView();
                Flush(host);
                var shell = Assert.Single(row.GetVisualDescendants().OfType<PropertyRowControl>());
                var title = Assert.Single(shell.GetVisualDescendants().OfType<TextBlock>(),
                    text => text.IsEffectivelyVisible && text.Text == row.Label);
                Assert.Equal(11, title.FontSize);
                Assert.DoesNotContain(title.GetVisualAncestors(), ancestor => ancestor is Button);
                Assert.Equal(blendTitle.FontSize, title.FontSize);
                Assert.Equal(blendTitle.Foreground?.ToString(), title.Foreground?.ToString());
                Assert.Equal(increment, row.Increment);
                Assert.True(row.ShowAnimationActions);
                var actions = row.GetVisualDescendants().OfType<Button>()
                    .Where(button => button.IsEffectivelyVisible && button.Classes.Contains("animation-property-action")).ToArray();
                Assert.Equal(3, actions.Length);
                Assert.All(actions, button => Assert.NotNull(button.Command));
                Assert.Equal(property, row.CommandParameter);
                Assert.InRange(row.Bounds.Width, 1, view.Bounds.Width);
                if (row.IsVector)
                {
                    var vector = UiTestActions.Find<VectorDraftInput>(row, inputName);
                    var prefix = property == AnimationProperty.POSITION ? "Position" : "Scale";
                    Assert.Equal(prefix + "XInput", vector.XInputName);
                    Assert.Equal(prefix + "YInput", vector.YInputName);
                    Assert.Same(UiTestActions.Find<NumericDraftInput>(vector, prefix + "XInput"), vector.FindFieldInput(row.XFieldKey));
                    Assert.True(vector.Bounds.Width > 0);
                    Assert.True(vector.Bounds.Width <= row.Bounds.Width);
                }
                else
                {
                    Assert.Equal(inputName, UiTestActions.Find<NumericDraftInput>(row, inputName).Name);
                }
            }
            Assert.Same(source, context.Session.DocumentSnapshot);
        }
        finally
        {
            host.Close();
        }
    }

    /// <summary>The official attributes are listed in the edit row of the rectangle and selected vector nodes. The old attributes are not exposed again.</summary>
    [AvaloniaFact]
    public async Task RectangleAndSelectedVectorNodeRowsExposeExactlyAllCurrentAnimationProperties()
    {
        await using var context = new MainWindowTestContext();
        await context.OpenMediaAsync();
        await UiTestActions.CreateSubtitleAsync(context);
        var session = context.Session;
        var effects = context.ViewModel.Effects;
        effects.TransformExpanded = true;
        effects.TypographyExpanded = true;
        effects.FillExpanded = true;
        effects.StrokeExpanded = true;
        effects.ShadowExpanded = true;
        effects.CompositeExpanded = true;
        effects.MaskExpanded = true;
        effects.PathExpanded = true;
        var node = new MaskNode { Position = new(10, 20) };
        var exposed = new HashSet<AnimationProperty>();
        using var view = new EffectsPanelView(effects, session);
        var host = new Window { Width = 650, Height = 1200, Content = view };
        host.Show();
        try
        {
            foreach (var mask in new ClipMask[]
            {
                new RectangleClipMask { BottomRight = new(400, 300) },
                new VectorClipMask { Contours = [new() { Nodes = [node] }] }
            })
            {
                session.Editor.SetClipMask(session.SelectedLayer!.Id, mask);
                if (mask is VectorClipMask)
                {
                    session.MaskEditing.SelectNode(node.Id);
                }
                Flush(host);
                foreach (var row in view.GetVisualDescendants().OfType<AnimationPropertyRowControl>())
                {
                    var property = Property(row);
                    Assert.Contains(property, AnimationPropertyMetadata.CurrentProperties);
                    exposed.Add(property);
                    Assert.Equal(AnimationPropertyMetadata.GetValueKind(property) == AnimationValueKind.SCALAR, row.IsScalar);
                    Assert.Equal(AnimationPropertyMetadata.GetValueKind(property) is AnimationValueKind.VECTOR or AnimationValueKind.VECTOR3, row.IsVector);
                    Assert.Equal(AnimationPropertyMetadata.GetValueKind(property) == AnimationValueKind.COLOR, row.IsColor);
                    Assert.False(string.IsNullOrWhiteSpace(row.Label));
                    Assert.True(row.ShowAnimationActions);
                    Assert.NotNull(row.AnimationOptionsCommand);
                    Assert.NotNull(row.AddKeyframeCommand);
                    Assert.NotNull(row.ResetCommand);
                    Assert.Single(row.GetVisualDescendants().OfType<PropertyRowControl>());
                }
            }
            Assert.Equal(25, AnimationPropertyMetadata.CurrentProperties.Length);
            Assert.Equal(AnimationPropertyMetadata.CurrentProperties.Order(), exposed.Order());
        }
        finally
        {
            host.Close();
        }
    }

    /// <summary>The language and topic remain unchanged. Only the erroneous fields are corrected, and all other valid inputs are committed.</summary>
    [AvaloniaTheory]
    [InlineData("PositionXInput")]
    [InlineData("ScaleXInput")]
    [InlineData("OpacityInput")]
    [InlineData("BlurInput")]
    public async Task InvalidCommonRowInputSurvivesLanguageAndThemeChangesUntilLostFocus(string inputName)
    {
        await using var context = new MainWindowTestContext();
        var originalLanguage = Localization.SelectedLanguageID;
        await context.OpenMediaAsync();
        await UiTestActions.CreateSubtitleAsync(context);
        var effects = context.ViewModel.Effects;
        effects.TransformExpanded = true;
        effects.CompositeExpanded = true;
        var input = UiTestActions.Find<NumericDraftInput>(context.Window, inputName);
        input.BringIntoView();
        Flush(context.Window);
        var text = Assert.Single(input.GetVisualDescendants().OfType<TextBox>());
        var originalText = input.RawText;
        var source = context.Session.DocumentSnapshot;
        try
        {
            Assert.True(text.Focus());
            UiTestActions.Press(context.Window, Key.A, RawInputModifiers.Control);
            context.Window.KeyTextInput("7e-");
            var other = UiTestActions.Find<NumericDraftInput>(context.Window, "RotationInput");
            other.RawText = "35";
            foreach (var language in new[] { "zh-CN", "en-US" })
            {
                Localization.SetLanguage(language);
                context.Window.RequestedThemeVariant = language == "zh-CN" ? ThemeVariant.Dark : ThemeVariant.Light;
                context.Session.RefreshEffectsInspectorTarget();
                Flush(context.Window);
                Assert.Equal("7e-", input.RawText);
                Assert.Equal("7e-", text.Text);
                Assert.Equal("7e-", RawAlias(effects, inputName));
                Assert.Equal("35", other.RawText);
                Assert.Same(source, context.Session.DocumentSnapshot);
            }
            Assert.True(UiTestActions.Find<SubtitleTimelineControl>(context.Window, "Timeline").Focus());
            Flush(context.Window);

            Assert.Equal(originalText, input.RawText);
            Assert.Equal(originalText, text.Text);
            Assert.Equal(originalText, RawAlias(effects, inputName));
            Assert.Equal("35", other.RawText);
            Assert.False(text.IsFocused);
            Assert.Equal(35, context.Session.SelectedLayer!.Transform.Rotation);
            Assert.False(context.Session.HasProjectDrafts);
            Assert.True(context.Session.Editor.Undo());
            Assert.Same(source, context.Session.DocumentSnapshot);
        }
        finally
        {
            effects.RestoreField(inputName);
            effects.RestoreField("RotationInput");
            context.Session.TryCommitDrafts(false);
            Localization.SetLanguage(originalLanguage);
        }
    }

    /// <summary>The synthetic fuzzy function uses a formal upper limit of 512. If the limit is exceeded, the value from the previous valid state will be restored during the commit process.</summary>
    [AvaloniaFact]
    public async Task BlurAcceptsTheMetadataMaximumAndRestoresItAfterAnOutOfRangeEdit()
    {
        await using var context = new MainWindowTestContext();
        await context.OpenMediaAsync();
        await UiTestActions.CreateSubtitleAsync(context);
        context.ViewModel.Effects.CompositeExpanded = true;
        var input = UiTestActions.Find<NumericDraftInput>(context.Window, "BlurInput");
        input.BringIntoView();
        Flush(context.Window);
        var text = Assert.Single(input.GetVisualDescendants().OfType<TextBox>());
        var source = context.Session.DocumentSnapshot;
        try
        {
            Assert.Equal((decimal)AnimationPropertyMetadata.GetMaximum(AnimationProperty.BLUR), input.Maximum);
            Type(context.Window, text, "512");
            Assert.Equal(512, context.Session.PreviewDocument.Layers[0].Blur);
            Assert.Same(source, context.Session.DocumentSnapshot);
            UiTestActions.Press(context.Window, Key.Enter);
            Flush(context.Window);
            Assert.Equal(512, context.Session.SelectedLayer!.Blur);
            var committed = context.Session.DocumentSnapshot;
            Type(context.Window, text, "512.5");
            Assert.Equal("512.5", input.RawText);
            UiTestActions.Press(context.Window, Key.Enter);
            Flush(context.Window);
            Assert.Equal("512", input.RawText);
            Assert.Equal("512", context.ViewModel.Effects.BlurText);
            Assert.False(context.Session.HasProjectDrafts);
            Assert.Same(committed, context.Session.DocumentSnapshot);
            Assert.True(context.Session.Editor.Undo());
            Assert.Same(source, context.Session.DocumentSnapshot);
        }
        finally
        {
            context.ViewModel.Effects.RestoreField("BlurInput");
            context.Session.TryCommitDrafts(false);
        }
    }

    /// <summary>The real drop-down selection for the mix mode only generates one edit. The open drop-down and language refresh do not overwrite the animation or add any undo options.</summary>
    [AvaloniaFact]
    public async Task BlendPointerSelectionCommitsOnceAndDropdownAndLanguageRefreshDoNotWriteUntouchedAnimation()
    {
        await using var context = new MainWindowTestContext();
        var originalLanguage = Localization.SelectedLanguageID;
        await context.OpenMediaAsync();
        await UiTestActions.CreateSubtitleAsync(context);
        var session = context.Session;
        var layerId = session.SelectedLayer!.Id;
        session.Editor.SetKeyframe(layerId, AnimationProperty.OPACITY, new(new(0), 0.2));
        session.Editor.SetKeyframe(layerId, AnimationProperty.OPACITY, new(new(5), 0.8));
        session.Editor.Reset(session.DocumentSnapshot);
        context.ViewModel.Effects.CompositeExpanded = true;
        var source = session.DocumentSnapshot;
        var tracks = session.SelectedLayer.Tracks;
        var blend = UiTestActions.Find<ComboBox>(context.Window, "BlendCombo");
        try
        {
            var opacity = UiTestActions.Find<NumericDraftInput>(context.Window, "OpacityInput");
            opacity.BringIntoView();
            Flush(context.Window);
            Assert.True(Assert.Single(opacity.GetVisualDescendants().OfType<TextBox>()).Focus());
            OpenDropdown(context.Window, blend);
            var item = Assert.IsAssignableFrom<Control>(blend.ContainerFromIndex((int)BlendMode.SCREEN));
            item.BringIntoView();
            Flush(context.Window);
            var root = Assert.IsAssignableFrom<TopLevel>(TopLevel.GetTopLevel(item));
            var point = item.TranslatePoint(new Avalonia.Point(item.Bounds.Width / 2, item.Bounds.Height / 2), root)!.Value;
            root.MouseDown(point, MouseButton.Left);
            root.MouseUp(point, MouseButton.Left);
            Flush(context.Window);
            Assert.Equal((int)BlendMode.SCREEN, blend.SelectedIndex);
            Assert.Equal(BlendMode.SCREEN, session.SelectedLayer!.Blend);
            Assert.Equal(tracks, session.SelectedLayer.Tracks);
            var committed = session.DocumentSnapshot;
            OpenDropdown(context.Window, blend);
            var items = blend.ItemsSource;
            var selected = blend.SelectedItem;
            for (var refresh = 0; refresh < 5; refresh++)
            {
                session.Tick();
                session.RefreshEffectsInspectorTarget();
                Flush(context.Window);
                Assert.True(blend.IsDropDownOpen);
                Assert.Same(items, blend.ItemsSource);
                Assert.Same(selected, blend.SelectedItem);
                Assert.Same(committed, session.DocumentSnapshot);
                Assert.Equal(tracks, session.SelectedLayer.Tracks);
            }
            blend.IsDropDownOpen = false;
            foreach (var language in new[] { "zh-CN", "en-US" })
            {
                Localization.SetLanguage(language);
                Flush(context.Window);
                Assert.Equal((int)BlendMode.SCREEN, blend.SelectedIndex);
                Assert.Equal((int)BlendMode.SCREEN, context.ViewModel.Effects.Blend);
                Assert.Same(committed, session.DocumentSnapshot);
            }
            Assert.True(session.Editor.Undo());
            Assert.Same(source, session.DocumentSnapshot);
            Assert.False(session.Editor.CanUndo);
        }
        finally
        {
            blend.IsDropDownOpen = false;
            Localization.SetLanguage(originalLanguage);
        }
    }

    private static AnimationProperty Property(AnimationPropertyRowControl row) => row.DataContext is AnimationPropertyRowViewModel model
        ? model.Target.Property : Assert.IsType<AnimationProperty>(row.CommandParameter);

    private static string RawAlias(EffectsPanelViewModel effects, string inputName) => inputName switch
    {
        "PositionXInput" => effects.PositionXText,
        "ScaleXInput" => effects.ScaleXText,
        "OpacityInput" => effects.OpacityText,
        "BlurInput" => effects.BlurText,
        _ => throw new ArgumentOutOfRangeException(nameof(inputName))
    };

    private static void Type(Window host, TextBox text, string value)
    {
        Assert.True(text.Focus());
        UiTestActions.Press(host, Key.A, RawInputModifiers.Control);
        host.KeyTextInput(value);
        Flush(host);
    }

    private static void OpenDropdown(Window host, ComboBox choice)
    {
        choice.BringIntoView();
        Flush(host);
        var root = Assert.IsAssignableFrom<TopLevel>(TopLevel.GetTopLevel(choice));
        var point = choice.TranslatePoint(new Avalonia.Point(choice.Bounds.Width / 2, choice.Bounds.Height / 2), root)!.Value;
        root.MouseDown(point, MouseButton.Left);
        root.MouseUp(point, MouseButton.Left);
        Flush(host);
        Assert.True(choice.IsDropDownOpen);
    }

    private static void Flush(Window host)
    {
        Dispatcher.UIThread.RunJobs();
        host.UpdateLayout();
    }
}
