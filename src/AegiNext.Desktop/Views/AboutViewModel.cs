using System.Globalization;
using System.Reflection;
using AegiNext.Desktop.Updates;

namespace AegiNext.Desktop.Views;

internal sealed class AboutViewModel
{
    internal AboutViewModel()
    {
        var assembly = typeof(AboutViewModel).Assembly;
        ProductName = assembly.GetCustomAttribute<AssemblyProductAttribute>()!.Product;
        Version = ApplicationVersion.Current;
        CopyrightNotice = string.Create(CultureInfo.InvariantCulture, $"Copyright © {DateTime.Now.Year} yosymph.org.");
    }

    /// <summary>The application name specified in the assembly declaration.</summary>
    public string ProductName { get; }

    /// <summary>The product version of the assembly is written during the publishing process.</summary>
    public string Version { get; }

    /// <summary>Use the copyright information for the current year.</summary>
    public string CopyrightNotice { get; }
}
