using System.Text.Json;
using AegiNext.Core.Timing;
using AegiNext.Desktop.Controllers;
using AegiNext.Desktop.Controls;
using AegiNext.Desktop.Controls.Common;
using AegiNext.Desktop.I18n;
using AegiNext.Desktop.Panels.Preview;
using AegiNext.Desktop.Panels.VideoInfo;
using AegiNext.Desktop.Settings;
using AegiNext.Desktop.Shortcuts;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using Avalonia.VisualTree;

namespace AegiNext.Desktop.Ui.Tests;

public sealed class VideoInfoPanelUiTests
{
    [AvaloniaFact]
    public async Task FloatingPanelShowsSourcePropertiesAtLowPreviewQualityAndReopensWithoutProbing()
    {
        var probeCalls = 0;
        using var metadata = JsonDocument.Parse("""
            {
                "chapters": [{ "id": 7, "tags": { "title": "Opening" }, "time_base": "1/1000" }]
            }
            """);
        var media = VideoPreviewProbe.Read(new()
        {
            ReportedStart = MediaTime.Zero, BitRate = 25_000_000,
            Streams = [new()
            {
                Index = 0, CodecType = "video", CodecName = "hevc", BitRate = 24_000_000,
                Video = new()
                {
                    Width = 3840, Height = 2160, AverageFrameRate = new(24000, 1001),
                    Color = new() { Transfer = "smpte2084" }
                }
            }, new()
            {
                Index = 6, CodecType = "audio", CodecName = "opus", BitRate = 192_000,
                Audio = new() { SampleRate = 48000, Channels = 2, ChannelLayout = "stereo" }
            }, new()
            {
                Index = 9, CodecType = "audio", CodecName = "flac", Audio = new() { Channels = 6 }
            }]
        }, metadata.RootElement.Clone());
        await using var context = new MainWindowTestContext(mediaProbe: (_, _) =>
        {
            Interlocked.Increment(ref probeCalls);
            return Task.FromResult(media);
        });
        await context.OpenMediaAsync();
        var quality = UiTestActions.Find<ComboBox>(context.Window, "QualityCombo");
        quality.SelectedItem = quality.Items.OfType<PreviewQualityChoice>().Single(choice => choice.Id == PreviewQuality.LOWEST);
        Dispatcher.UIThread.RunJobs();
        Assert.Equal(new PixelSize(568, 320), UiTestActions.Find<EffectCanvasControl>(context.Window, "EffectCanvas").MaximumPreviewSize);

        for (var opening = 0; opening < 2; opening++)
        {
            await context.ViewModel.ExecuteCommandAsync(WorkbenchCommand.VIEW_VIDEO_INFO);
            var floating = Assert.Single(context.Window.Layouts.FloatingWindows);
            try
            {
                floating.UpdateLayout();
                Dispatcher.UIThread.RunJobs();
                floating.UpdateLayout();
                string Value(string sectionTitle, string key)
                {
                    var section = Assert.Single(floating.GetVisualDescendants().OfType<PropertySection>(),
                        candidate => Equals(candidate.Header, sectionTitle));
                    var field = Assert.Single(section.GetVisualDescendants().OfType<PropertyRowControl>(),
                        candidate => Equals(candidate.Header, Localization.Get("VideoInfo." + key)));
                    return Assert.IsType<string>(Assert.Single(field.GetVisualDescendants().OfType<SelectableTextBlock>()).Text);
                }

                var picture = Localization.Get("VideoInfo.Picture");
                var rates = Localization.Get("VideoInfo.BitRate");
                Assert.Equal("3840 × 2160", Value(picture, "Dimensions"));
                Assert.Equal($"{24000m / 1001:0.###} fps (24000/1001)", Value(picture, "FrameRate"));
                Assert.Equal("24 Mb/s", Value(rates, "StreamBitRate"));
                Assert.Equal("25 Mb/s", Value(rates, "ContainerBitRate"));
                Assert.Equal("HDR (PQ)", Value(Localization.Get("VideoInfo.Color"), "DynamicRange"));
                var firstAudio = Localization.Format("VideoInfo.AudioTrack", 6);
                var secondAudio = Localization.Format("VideoInfo.AudioTrack", 9);
                Assert.Equal("opus", Value(firstAudio, "AudioCodec"));
                Assert.Equal("192 kb/s", Value(firstAudio, "AudioBitRate"));
                Assert.Equal(Localization.Get("Workbench.Yes"), Value(firstAudio, "PreviewSelection"));
                Assert.Equal("flac", Value(secondAudio, "AudioCodec"));
                Assert.Equal(Localization.Get("Workbench.No"), Value(secondAudio, "PreviewSelection"));
                var details = UiTestActions.Find<PropertySection>(floating, "MetadataSection");
                Assert.True(details.IsVisible);
                details.IsExpanded = true;
                var tree = UiTestActions.Find<TreeView>(floating, "MetadataTree");
                var chapters = Assert.IsType<VideoInfoMetadataNode>(Assert.Single(tree.Items));
                Assert.Equal(Localization.Get("VideoInfo.Chapters"), chapters.Label);
                var chapterGroup = Assert.IsType<TreeViewItem>(tree.ContainerFromItem(chapters));
                chapterGroup.IsExpanded = true;
                floating.UpdateLayout();
                var chapter = Assert.Single(chapters.Children);
                Assert.Contains("Opening", chapter.Label);
                Assert.IsType<TreeViewItem>(chapterGroup.ContainerFromItem(chapter)).IsExpanded = true;
                floating.UpdateLayout();
                Assert.Contains(tree.GetVisualDescendants().OfType<SelectableTextBlock>(), text => text.Text == "1/1000");

            }
            finally
            {
                floating.Close();
                Dispatcher.UIThread.RunJobs();
            }
            Assert.Empty(context.Window.Layouts.FloatingWindows);
        }
        Assert.Equal(1, probeCalls);
    }
}
