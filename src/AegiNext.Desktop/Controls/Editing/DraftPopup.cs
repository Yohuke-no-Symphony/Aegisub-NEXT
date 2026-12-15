using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;

namespace AegiNext.Desktop.Controls;

/// <summary>Draft of the request host verification before closing. Keep the original pop-up window and input when canceling; no business transactions are involved.</summary>
public sealed class DraftPopup : PopupFlyoutBase
{
    /// <summary>Input controls for the layer display.</summary>
    public Control? Child { get; set; }

    /// <summary>The range of the target control where the projectile will land.</summary>
    public Rect? PlacementRect
    {
        get => Popup.PlacementRect;
        set => Popup.PlacementRect = value;
    }

    /// <summary>When the host is destroyed or the target becomes invalid, the layer will be closed, and no further verification requests will be sent.</summary>
    public void ForceClose()
    {
        HideCore(false);
    }

    /// <inheritdoc />
    protected override Control CreatePresenter()
    {
        return Child ?? throw new InvalidOperationException("Draft popup requires content before opening.");
    }
}
