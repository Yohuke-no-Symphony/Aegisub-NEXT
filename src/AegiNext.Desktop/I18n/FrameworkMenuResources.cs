using Avalonia.Controls;
using Avalonia.Styling;

namespace AegiNext.Desktop.I18n;

internal sealed class FrameworkMenuResources : ResourceProvider
{
    private ResourceDictionary labels = new();

    /// <inheritdoc />
    public override bool HasResources => labels.HasResources;

    /// <inheritdoc />
    public override bool TryGetResource(object key, ThemeVariant? theme, out object? value)
    {
        return labels.TryGetResource(key, theme, out value);
    }

    /// <inheritdoc />
    protected override void OnAddOwner(IResourceHost owner)
    {
        base.OnAddOwner(owner);
        UpdateLabels();
        Localization.LanguageChanged += OnLanguageChanged;
    }

    /// <inheritdoc />
    protected override void OnRemoveOwner(IResourceHost owner)
    {
        Localization.LanguageChanged -= OnLanguageChanged;
        base.OnRemoveOwner(owner);
    }

    private void OnLanguageChanged(object? sender, EventArgs e)
    {
        UpdateLabels();
        RaiseResourcesChanged();
    }

    private void UpdateLabels()
    {
        var resources = new ResourceDictionary
        {
            ["StringTextFlyoutCutText"] = Localization.Get("Menus.Cut"),
            ["StringTextFlyoutCopyText"] = Localization.Get("Menus.Copy"),
            ["StringTextFlyoutPasteText"] = Localization.Get("Menus.Paste")
        };
        DockMenuLocalization.Apply(resources);
        labels = resources;
    }
}
