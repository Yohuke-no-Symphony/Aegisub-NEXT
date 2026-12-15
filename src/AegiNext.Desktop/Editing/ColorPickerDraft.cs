using System.Globalization;
using System.Runtime.CompilerServices;
using AegiNext.Core.Projects;
using Avalonia.Media;
using CommunityToolkit.Mvvm.ComponentModel;

namespace AegiNext.Desktop.Editing;

/// <summary>Drafting the synchronization dialog between the color wheel, sRGB bytes, and HEX. Maintaining the linear accuracy of the unedited components.</summary>
internal sealed class ColorPickerDraft : ObservableObject
{
    private string red = string.Empty;
    private string green = string.Empty;
    private string blue = string.Empty;
    private string alpha = string.Empty;
    private string hex = string.Empty;
    private HsvColor hsv;

    internal ColorPickerDraft(SceneColor initial, bool isAlphaEnabled)
    {
        IsAlphaEnabled = isAlphaEnabled;
        Value = initial;
        SetValue(initial);
    }

    internal event Action? Changed;
    internal SceneColor Value { get; private set; }
    internal string? ErrorKey { get; private set; }
    public bool IsAlphaEnabled { get; }
    public double WheelShade => 1 - hsv.V;
    public string Red { get => red; set => EditChannel(ref red, value); }
    public string Green { get => green; set => EditChannel(ref green, value); }
    public string Blue { get => blue; set => EditChannel(ref blue, value); }
    public string Alpha { get => alpha; set => EditChannel(ref alpha, value); }

    public string Hex
    {
        get => hex;
        set
        {
            if (!SetProperty(ref hex, value))
            {
                return;
            }

            var token = value.Trim();
            if (!ColorHexCodec.TryParse(token.StartsWith('#') ? token : "#" + token, Value.Alpha, IsAlphaEnabled, out var color))
            {
                SetError("ColorPicker.InvalidHex");
                return;
            }
            Update(color, SceneColorConversion.ToColor(color).ToHsv(), writeHex: false);
        }
    }

    public HsvColor Hsv
    {
        get => hsv;
        set
        {
            if (value == hsv)
            {
                return;
            }

            var opacity = IsAlphaEnabled && !value.A.Equals(hsv.A) ? value.A : Value.Alpha;
            var color = value.H.Equals(hsv.H) && value.S.Equals(hsv.S) && value.V.Equals(hsv.V)
                ? Value : SceneColorConversion.FromColor(value.ToRgb());
            Update(color with { Alpha = opacity }, new(opacity, value.H, value.S, value.V));
        }
    }

    internal void SetValue(SceneColor color)
    {
        var next = IsAlphaEnabled ? color : color with { Alpha = Value.Alpha };
        Update(next, SceneColorConversion.ToColor(next).ToHsv());
    }

    private void EditChannel(ref string field, string text, [CallerMemberName] string? name = null)
    {
        if (!SetProperty(ref field, text, name))
        {
            return;
        }

        if (!byte.TryParse(red, NumberStyles.None, CultureInfo.InvariantCulture, out var r) ||
            !byte.TryParse(green, NumberStyles.None, CultureInfo.InvariantCulture, out var g) ||
            !byte.TryParse(blue, NumberStyles.None, CultureInfo.InvariantCulture, out var b) ||
            !byte.TryParse(alpha, NumberStyles.None, CultureInfo.InvariantCulture, out var a))
        {
            SetError("ColorPicker.InvalidChannel");
            return;
        }

        var previous = SceneColorConversion.ToColor(Value);
        var rgb = Color.FromArgb(a, r, g, b);
        var linear = SceneColorConversion.FromColor(rgb);
        var next = new SceneColor(r == previous.R ? Value.Red : linear.Red,
            g == previous.G ? Value.Green : linear.Green, b == previous.B ? Value.Blue : linear.Blue,
            IsAlphaEnabled && a != previous.A ? a / 255d : Value.Alpha);
        var nextHsv = r == previous.R && g == previous.G && b == previous.B ? hsv : rgb.ToHsv();
        Update(next, nextHsv, writeChannels: false);
    }

    private void Update(SceneColor color, HsvColor spectrum, bool writeChannels = true, bool writeHex = true)
    {
        Value = color;
        var rgb = SceneColorConversion.ToColor(color);
        if (writeChannels)
        {
            SetProperty(ref red, rgb.R.ToString(CultureInfo.InvariantCulture), nameof(Red));
            SetProperty(ref green, rgb.G.ToString(CultureInfo.InvariantCulture), nameof(Green));
            SetProperty(ref blue, rgb.B.ToString(CultureInfo.InvariantCulture), nameof(Blue));
            SetProperty(ref alpha, rgb.A.ToString(CultureInfo.InvariantCulture), nameof(Alpha));
        }
        if (writeHex)
        {
            SetProperty(ref hex, ColorHexCodec.Format(color, IsAlphaEnabled && rgb.A < 255), nameof(Hex));
        }
        if (SetProperty(ref hsv, new HsvColor(color.Alpha, spectrum.H, spectrum.S, spectrum.V), nameof(Hsv)))
        {
            OnPropertyChanged(nameof(WheelShade));
        }
        SetError(null);
    }

    private void SetError(string? errorKey)
    {
        ErrorKey = errorKey;
        Changed?.Invoke();
    }
}
