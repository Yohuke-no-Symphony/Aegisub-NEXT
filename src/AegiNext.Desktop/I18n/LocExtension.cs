using Avalonia;
using Avalonia.Markup.Xaml;

namespace AegiNext.Desktop.I18n;

/// <summary>Provide a binding for the XAML text attribute that updates with the current language.</summary>
public sealed class LocExtension : MarkupExtension
{
    public string Key { get; set; } = string.Empty;

    /// <inheritdoc />
    public override object ProvideValue(IServiceProvider serviceProvider)
    {
        return Localization.Observe(Key).ToBinding();
    }
}
