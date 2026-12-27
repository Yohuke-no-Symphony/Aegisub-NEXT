using System.Windows.Input;
using AegiNext.Desktop.I18n;
using AegiNext.Desktop.Menus;
using AegiNext.Desktop.Settings;
using AegiNext.Desktop.Shortcuts;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Material.Icons;
using Material.Icons.Avalonia;

namespace AegiNext.Desktop.Ui.Tests;

/// <summary>Verified the semantic descriptions, icons, and real-time menu lifecycle aspects at the root level of the effect library menu.</summary>
public sealed class EffectLibraryMenuUiTests
{
    /// <summary>The complete and folded menus display the expected multilingual text, along with icons, sub-items, and project status.</summary>
    [AvaloniaTheory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task WindowLibraryBranchUsesCanonicalLabelsAndIconInBothMenuLayouts(bool overflow)
    {
        await using var context = new MainWindowTestContext();
        var catalog = new WorkbenchMenuCatalog(context.Window.GetCommand);
        catalog.Update(context.Session.Preferences);
        using var bar = new WindowMenuBar(catalog);
        var window = new Window { Width = 1000, Height = 400, Content = bar };
        MenuItem? library = null;
        try
        {
            window.Show();
            window.UpdateLayout();
            Dispatcher.UIThread.RunJobs();
            bar.SetAvailableWidth(overflow ? 1 : double.PositiveInfinity);
            window.UpdateLayout();
            Dispatcher.UIThread.RunJobs();
            library = FindWindowLibrary(bar, context.Window.GetCommand(WorkbenchCommand.OPEN_STYLE_LIBRARY), overflow);
            var children = library.Items.OfType<MenuItem>().ToArray();
            var icon = Assert.IsType<MaterialIcon>(library.Icon);
            var snapshot = context.Session.Editor.Snapshot;
            Assert.Equal(MaterialIconKind.ViewGridOutline, icon.Kind);
            Assert.True(icon.Drawing.Geometry!.Bounds.Width > 0 && icon.Drawing.Geometry.Bounds.Height > 0);
            library.IsSubMenuOpen = true;
            foreach (var language in new[] { "en-US", "zh-CN", "ja-JP", "en-US" })
            {
                Localization.SetLanguage(language);
                catalog.RefreshLanguage();
                Dispatcher.UIThread.RunJobs();
                bar.SetAvailableWidth(overflow ? 1 : double.PositiveInfinity);
                var current = FindWindowLibrary(bar, context.Window.GetCommand(WorkbenchCommand.OPEN_STYLE_LIBRARY), overflow);
                Assert.Same(library, current);
                Assert.Equal(ExpectedHeader(language), current.Header);
                Assert.Same(icon, current.Icon);
                Assert.Equal(MaterialIconKind.ViewGridOutline, icon.Kind);
                Assert.True(current.IsSubMenuOpen);
                Assert.Equal(children, current.Items.OfType<MenuItem>());
                Assert.Equal(ExpectedChildren(language), children.Select(child => Assert.IsType<string>(child.Header)));
                Assert.Equal(new[] { WorkbenchCommand.OPEN_STYLE_LIBRARY, WorkbenchCommand.OPEN_EFFECT_SCRIPT_LIBRARY,
                    WorkbenchCommand.OPEN_VOICE_LIBRARY, WorkbenchCommand.OPEN_EXPORT_PRESET_LIBRARY, WorkbenchCommand.OPEN_EFFECT_LIBRARY_TRANSFER }.Select(context.Window.GetCommand), children.Select(child => child.Command));
                Assert.Same(snapshot, context.Session.Editor.Snapshot);
                Assert.False(context.Session.Editor.CanUndo);
            }
        }
        finally
        {
            if (library is not null)
            {
                library.IsSubMenuOpen = false;
            }
            window.Close();
        }
    }

    /// <summary>The native root language retains the same cache and sub-commands; macOS applies menu reuse for this icon.</summary>
    [AvaloniaFact]
    public async Task NativeLibraryBranchKeepsItsIconAndCommandsAcrossAllThreeLanguages()
    {
        await using var context = new MainWindowTestContext();
        context.Session.UpdatePreferences(context.Session.Preferences with { WindowMenuOnMac = false });
        var native = Assert.IsType<NativeMenu>(NativeMenu.GetMenu(context.Window));
        var style = context.Window.GetCommand(WorkbenchCommand.OPEN_STYLE_LIBRARY);
        var first = FindNativeLibrary(native, style);
        var icon = Assert.IsType<Bitmap>(first.Icon);
        Assert.Equal(new Avalonia.PixelSize(24, 24), icon.PixelSize);
        var children = first.Menu!.Items.OfType<NativeMenuItem>().ToArray();
        var snapshot = context.Session.Editor.Snapshot;
        foreach (var language in new[] { "en-US", "zh-CN", "ja-JP", "en-US" })
        {
            Localization.SetLanguage(language);
            Dispatcher.UIThread.RunJobs();
            var current = FindNativeLibrary(native, style);
            Assert.Equal(ExpectedHeader(language), current.Header);
            Assert.Same(icon, current.Icon);
            Assert.Equal(children, current.Menu!.Items.OfType<NativeMenuItem>());
            Assert.Equal(ExpectedChildren(language), children.Select(child => child.Header));
            Assert.Equal(new[] { WorkbenchCommand.OPEN_STYLE_LIBRARY, WorkbenchCommand.OPEN_EFFECT_SCRIPT_LIBRARY,
                WorkbenchCommand.OPEN_VOICE_LIBRARY, WorkbenchCommand.OPEN_EXPORT_PRESET_LIBRARY, WorkbenchCommand.OPEN_EFFECT_LIBRARY_TRANSFER }.Select(context.Window.GetCommand), children.Select(child => child.Command));
            Assert.Same(snapshot, context.Session.Editor.Snapshot);
            Assert.False(context.Session.Editor.CanUndo);
            if (OperatingSystem.IsMacOS())
            {
                var applicationMenu = Assert.IsType<NativeMenu>(NativeMenu.GetMenu(Avalonia.Application.Current!));
                var applicationLibrary = Assert.Single(applicationMenu.Items.OfType<NativeMenuItem>(),
                    item => item.Menu?.Items.OfType<NativeMenuItem>().Any(child => ReferenceEquals(child.Command, style)) == true);
                Assert.Equal(ExpectedHeader(language), applicationLibrary.Header);
                Assert.Same(icon, applicationLibrary.Icon);
            }
        }
    }

    /// <summary>Multiple registered windows share the same icon cache for the effect library. Closing auxiliary windows does not cause the main window icon to become invalid.</summary>
    [AvaloniaFact]
    public async Task RegisteredWindowsShareTheLibraryIconWithoutChangingItsLifetimeOnAuxiliaryClose()
    {
        await using var context = new MainWindowTestContext();
        var main = Assert.IsType<NativeMenu>(NativeMenu.GetMenu(context.Window));
        var style = context.Window.GetCommand(WorkbenchCommand.OPEN_STYLE_LIBRARY);
        var icon = Assert.IsType<Bitmap>(FindNativeLibrary(main, style).Icon);
        context.Window.GetCommand(WorkbenchCommand.OPEN_SETTINGS).Execute(null);
        var settings = Assert.Single(context.Window.OwnedWindows.OfType<SettingsWindow>());
        try
        {
            var auxiliary = Assert.IsType<NativeMenu>(NativeMenu.GetMenu(settings));
            Assert.Same(icon, FindNativeLibrary(auxiliary, style).Icon);
            settings.Close();
            await settings.CloseCompletion;
            Assert.False(settings.IsVisible);
            Assert.Same(icon, FindNativeLibrary(main, style).Icon);
            using var stream = new MemoryStream();
            icon.Save(stream, PngBitmapEncoderOptions.Default);
            Assert.True(stream.Length > 0);
        }
        finally
        {
            settings.Close();
        }
    }

    private static MenuItem FindWindowLibrary(WindowMenuBar bar, ICommand style, bool overflow)
    {
        var menu = Assert.IsType<Menu>(bar.Content);
        IEnumerable<MenuItem> roots;
        if (overflow)
        {
            var compactRoot = Assert.Single(menu.Items.OfType<MenuItem>());
            Assert.Equal("☰", compactRoot.Header);
            Assert.Equal(WorkbenchMenuCatalog.Groups.Length, compactRoot.Items.Count);
            roots = compactRoot.Items.OfType<MenuItem>();
        }
        else
        {
            Assert.Equal("MainMenu", menu.Name);
            roots = menu.Items.OfType<MenuItem>();
        }
        return Assert.Single(roots.SelectMany(item => item.Items.OfType<MenuItem>()),
            item => item.Items.OfType<MenuItem>().Any(child => ReferenceEquals(child.Command, style)));
    }

    private static NativeMenuItem FindNativeLibrary(NativeMenu menu, ICommand style)
    {
        return Assert.Single(menu.Items.OfType<NativeMenuItem>().SelectMany(item => item.Menu!.Items.OfType<NativeMenuItem>()),
            item => item.Menu?.Items.OfType<NativeMenuItem>().Any(child => ReferenceEquals(child.Command, style)) == true);
    }

    private static string ExpectedHeader(string language)
    {
        return language switch
        {
            "zh-CN" => "资源库",
            "ja-JP" => "リソースライブラリ",
            _ => "Resource Library"
        };
    }

    private static string[] ExpectedChildren(string language)
    {
        return language switch
        {
            "zh-CN" => ["样式库", "特效脚本", "角色声库", "压制预设", "导入与导出"],
            "ja-JP" => ["スタイルライブラリ", "エフェクトスクリプト", "キャラクター音声ライブラリ", "エンコードプリセット", "インポートとエクスポート"],
            _ => ["Style Library", "Effect Scripts", "Character Voice Library", "Encoding Presets", "Import & Export"]
        };
    }
}
