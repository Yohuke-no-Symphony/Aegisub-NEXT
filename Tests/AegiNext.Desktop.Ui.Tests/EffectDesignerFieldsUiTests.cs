using AegiNext.Application.EffectDesigns;
using AegiNext.Desktop.EffectDesigner;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;

namespace AegiNext.Desktop.Ui.Tests;

public sealed class EffectDesignerFieldsUiTests
{
    [AvaloniaFact]
    public async Task FillDurationAndCoordinatesChangeModesAndKeepDraftsWithoutRewritingTheLine()
    {
        using var environment = new UiTestEnvironment(disableAutomaticUpdates: true);
        await using var app = StyleExchangeUiTestFonts.CreateContext(environment.DirectoryPath);
        await app.Initialization;
        var window = new EffectDesignerWindow(app, null);
        try
        {
            window.Show();
            Dispatcher.UIThread.RunJobs();
            var session = window.Session;
            var canvas = window.FindControl<BlockCanvas>("Blocks")!;
            var layer = window.FindControl<Canvas>("FieldLayer")!;
            var segment = session.Selected!.Id;
            UiTestActions.Click(window, "Add_rise");
            var endpoint = session.Selected!.Children[1].Id;

            void ClickField(Guid id, string key)
            {
                var box = canvas.FieldBounds(id, key);
                Assert.True(box.HasValue, key);
                var point = canvas.TranslatePoint(box.Value.Center, window)!.Value;
                window.MouseMove(point);
                window.MouseDown(point, MouseButton.Left);
                window.MouseUp(point, MouseButton.Left);
                Dispatcher.UIThread.RunJobs();
            }

            Border Component(string axis, string expected)
            {
                var input = Assert.IsType<TextBox>(Assert.Single(layer.Children));
                var badge = Assert.IsType<Border>(input.InnerLeftContent);
                Assert.Equal(axis, Assert.IsType<TextBlock>(badge.Child).Text);
                Assert.Equal(expected, input.Text);
                Assert.True(badge.IsEffectivelyVisible && badge.Bounds.Width > 0);
                Assert.True(badge.Bounds.Width < input.Bounds.Width);
                return badge;
            }

            void Type(string text, Key key)
            {
                var input = Assert.IsType<TextBox>(Assert.Single(layer.Children));
                Assert.True(input.IsFocused);
                window.KeyTextInput(text);
                Assert.Equal(text, input.Text);
                UiTestActions.Press(window, key);
                Dispatcher.UIThread.RunJobs();
            }

            var header = session.Document.Nodes[0];
            ClickField(header.Id, "workName");
            Type("逐字上移", Key.Enter);
            Assert.Equal("逐字上移", session.Document.Name);
            Assert.Equal(header.Text, session.Document.Nodes[0].Text);
            ClickField(segment, "duration");
            Type("240ms", Key.Enter);
            Assert.Contains("segment motion fixed 240ms pingpong", session.ValidSource);
            Assert.Empty(layer.Children);
            ClickField(endpoint, "y");
            var y = Component("Y", "-20");
            Type("-35", Key.Enter);
            Assert.Contains("position offset(0, -35)", session.ValidSource);
            Assert.Contains("-35", UiTestActions.Find<TextBox>(window, "BlockText").Text);
            UiTestActions.Click(window, "Undo");
            Assert.Contains("position offset(0, -20)", session.ValidSource);
            Assert.Contains("fixed 240ms", session.ValidSource);

            ClickField(endpoint, "x");
            var x = Component("X", "0");
            Assert.NotEqual(x.Background, y.Background);
            Type("45", Key.Tab);
            Component("Y", "-20");
            Type("-21", Key.Escape);
            Assert.Contains("position offset(45, -20)", session.ValidSource);
            ClickField(segment, "pingpong");
            var choice = Assert.IsType<ComboBox>(Assert.Single(layer.Children));
            Assert.True(choice.IsDropDownOpen);
            choice.SelectedIndex = 0;
            choice.IsDropDownOpen = false;
            Dispatcher.UIThread.RunJobs();
            Assert.DoesNotContain("pingpong", session.ValidSource);
            var previous = session.ValidSource;
            ClickField(endpoint, "y");
            Type("group.index +", Key.Enter);
            Assert.False(session.CanRun);
            Assert.Equal(previous, session.ValidSource);
            Assert.True(await window.FlushAsync());
            var saved = await session.Store.LoadAsync(session.Document.WorkId);
            Assert.EndsWith("group.index +", saved.Drafts[endpoint]);
            window.OpenDocument(saved);
            ClickField(endpoint, "y");
            Component("Y", "group.index +");
            Type("-30", Key.Enter);
            Assert.Empty(session.Document.Drafts);
            Assert.Contains("offset(45, -30)", session.ValidSource);
            ClickField(segment, "duration");
            window.KeyTextInput("160ms");
            Assert.True(await window.FlushAsync());
            Assert.Contains("fixed 160ms", session.ValidSource);
            ClickField(endpoint, "y");
            Type("-38", Key.Enter);
            UiTestActions.Click(window, "Add_scale");
            var children = session.Document.Nodes.Walk().Single(node => node.Id == segment).Children;
            Assert.Equal(2, children.Length);
            Assert.All(children, action => Assert.All(action.Children, child => Assert.Equal("at", child.Kind)));
        }
        finally
        {
            window.Close();
            await window.DisposalCompletion;
        }
    }
}
