using System.Buffers.Binary;
using AegiNext.Desktop.Controls.Common;
using AegiNext.Desktop.Layouts;
using AegiNext.Desktop.Settings;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Avalonia.Threading;
using Avalonia.VisualTree;

namespace AegiNext.Desktop.Ui.Tests;

/// <summary>Verify the embedded resources, platform dimensions, and window rendering behavior of desktop icons.</summary>
public sealed class AppIconUiTests
{
    private const int ICO_HEADER_LENGTH = 6;
    private const int ICO_ENTRY_LENGTH = 16;
    private static readonly int[] windowsIconSizes = [16, 20, 24, 32, 40, 48, 64, 128, 256];
    private static readonly Uri iconUri = new("avares://aegi-next/Assets/AppIcon.ico");

    /// <summary>Independently decodes each size in ICO, covering both the taskbar and high DPI system icons.</summary>
    [AvaloniaFact]
    public void EmbeddedWindowsIconContainsDecodableFramesForEveryTargetSize()
    {
        var bytes = ReadResource(iconUri);
        Assert.True(bytes.Length >= ICO_HEADER_LENGTH);
        Assert.Equal((ushort)0, BinaryPrimitives.ReadUInt16LittleEndian(bytes));
        Assert.Equal((ushort)1, BinaryPrimitives.ReadUInt16LittleEndian(bytes.AsSpan(2)));
        var count = BinaryPrimitives.ReadUInt16LittleEndian(bytes.AsSpan(4));
        Assert.Equal(windowsIconSizes.Length, count);
        var directoryLength = ICO_HEADER_LENGTH + count * ICO_ENTRY_LENGTH;
        Assert.True(bytes.Length >= directoryLength);
        var actualSizes = new List<int>();

        for (var index = 0; index < count; index++)
        {
            var entry = bytes.AsSpan(ICO_HEADER_LENGTH + index * ICO_ENTRY_LENGTH, ICO_ENTRY_LENGTH);
            var width = entry[0] == 0 ? 256 : entry[0];
            var height = entry[1] == 0 ? 256 : entry[1];
            Assert.Equal(width, height);
            Assert.Equal((byte)0, entry[3]);
            var length = BinaryPrimitives.ReadUInt32LittleEndian(entry[8..]);
            var offset = BinaryPrimitives.ReadUInt32LittleEndian(entry[12..]);
            Assert.InRange(offset, (uint)directoryLength, (uint)bytes.Length);
            Assert.InRange(length, 1u, (uint)bytes.Length - offset);

            var singleFrame = new byte[ICO_HEADER_LENGTH + ICO_ENTRY_LENGTH + checked((int)length)];
            bytes.AsSpan(0, ICO_HEADER_LENGTH).CopyTo(singleFrame);
            BinaryPrimitives.WriteUInt16LittleEndian(singleFrame.AsSpan(4), 1);
            entry.CopyTo(singleFrame.AsSpan(ICO_HEADER_LENGTH));
            BinaryPrimitives.WriteUInt32LittleEndian(singleFrame.AsSpan(ICO_HEADER_LENGTH + 12),
                ICO_HEADER_LENGTH + ICO_ENTRY_LENGTH);
            bytes.AsSpan(checked((int)offset), checked((int)length))
                .CopyTo(singleFrame.AsSpan(ICO_HEADER_LENGTH + ICO_ENTRY_LENGTH));
            using var stream = new MemoryStream(singleFrame);
            using var bitmap = new Bitmap(stream);
            Assert.Equal(new PixelSize(width, height), bitmap.PixelSize);
            actualSizes.Add(width);
        }

        Assert.Equal(windowsIconSizes, actualSizes.Order().ToArray());
    }

    /// <summary>It has been confirmed that Avalonia uses the same resources for default rollback icons and explicit window icons.</summary>
    [AvaloniaFact]
    public void AvaloniaDefaultIconMatchesTheExplicitApplicationIcon()
    {
        var defaultIcon = ReadResource(new("avares://aegi-next/!__AvaloniaDefaultWindowIcon"));
        var explicitIcon = ReadResource(iconUri);
        Assert.Equal(explicitIcon, defaultIcon);
        using var stream = new MemoryStream(defaultIcon);
        using var bitmap = new Bitmap(stream);
        Assert.True(bitmap.PixelSize.Width > 0);
        Assert.Equal(bitmap.PixelSize.Width, bitmap.PixelSize.Height);
    }

    /// <summary>Real main windows, Dock floating windows, configuration windows, and regular windows all use application-level icons.</summary>
    [AvaloniaFact]
    public async Task MainFloatingSettingsAndOrdinaryWindowsReceiveTheApplicationIcon()
    {
        await using var context = new MainWindowTestContext();
        var ordinary = new Window { Width = 320, Height = 240 };
        var settings = new SettingsWindow(new());
        Window? floating = null;
        try
        {
            ordinary.Show(context.Window);
            settings.Show(context.Window);
            context.Window.Layouts.Float(WorkbenchPanelIds.PREVIEW);
            Dispatcher.UIThread.RunJobs();
            floating = Assert.Single(context.Window.Layouts.FloatingWindows);
            Assert.IsType<WorkbenchFloatingHostWindow>(floating);

            foreach (var window in new[] { context.Window, floating, settings, ordinary })
            {
                FlushLayout(window);
                Assert.True(window.IsVisible);
                Assert.IsType<WindowIcon>(window.Icon);
                foreach (var titleBar in window.GetVisualDescendants().OfType<WindowTitleBar>())
                {
                    Assert.DoesNotContain(titleBar.GetVisualDescendants().OfType<Image>(),
                        image => image.Name == "ApplicationIcon");
                }
            }
        }
        finally
        {
            floating?.Close();
            settings.Close();
            ordinary.Close();
            Assert.False(settings.IsVisible);
            Assert.False(ordinary.IsVisible);
            Assert.True(floating is null || !floating.IsVisible);
        }
    }

    private static byte[] ReadResource(Uri uri)
    {
        Assert.True(AssetLoader.Exists(uri));
        using var source = AssetLoader.Open(uri);
        using var buffer = new MemoryStream();
        source.CopyTo(buffer);
        return buffer.ToArray();
    }

    private static void FlushLayout(Window window)
    {
        Dispatcher.UIThread.RunJobs();
        window.UpdateLayout();
        Dispatcher.UIThread.RunJobs();
        AvaloniaHeadlessPlatform.ForceRenderTimerTick();
    }
}
