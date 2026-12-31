using Microsoft.UI.Input;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;

namespace Fenpo.App.Controls;

/// <summary>
/// A phone, tablet or PC in the picture of <see cref="DeviceLayoutView"/>. The user drags it or moves it with the
/// arrow keys.
/// </summary>
public sealed partial class DeviceBox : ContentControl
{
    // Under this width a name stands upright in a box that is higher than wide, as phones are.
    private const double _narrow = 64;

    // Less than this shows no more than a letter or two of a name; the icon says more.
    private const double _least = 48;

    private readonly Border _frame = new();
    private readonly TextBlock _name = new();
    private readonly TextBlock _icon = new();

    /// <summary>
    /// Initializes a new instance of the <see cref="DeviceBox"/> class.
    /// </summary>
    /// <param name="deviceId">The device.</param>
    /// <param name="frame">Style of the box.</param>
    /// <param name="text">Style of its name.</param>
    public DeviceBox(string deviceId, Style frame, Style text)
    {
        DeviceId = deviceId;
        _frame.Style = frame;
        _name.Style = _icon.Style = text;
        _icon.FontFamily = (FontFamily)Application.Current.Resources["SymbolThemeFontFamily"];
        _icon.FontSize = 14;
        _frame.Child = new Grid { Children = { _name, _icon } };
        Content = _frame;
        IsTabStop = true;
        UseSystemFocusVisuals = true;
        HorizontalContentAlignment = HorizontalAlignment.Stretch;
        VerticalContentAlignment = VerticalAlignment.Stretch;

        // A finger drags the box, not the page under it.
        ManipulationMode = Microsoft.UI.Xaml.Input.ManipulationModes.None;
        ProtectedCursor = InputSystemCursor.Create(InputSystemCursorShape.SizeAll);
    }

    /// <summary>Gets the device.</summary>
    public string DeviceId { get; }

    /// <summary>Gets or sets what it is, in words.</summary>
    public string KindName { get; set; } = string.Empty;

    /// <summary>
    /// Shows a device.
    /// </summary>
    /// <param name="name">Its name.</param>
    /// <param name="glyph">Its icon, for a box too small for the name.</param>
    /// <param name="reachable">Whether the mouse can go there now.</param>
    /// <param name="width">Width.</param>
    /// <param name="height">Height.</param>
    public void Show(string name, string glyph, bool reachable, double width, double height)
    {
        Width = width;
        Height = height;
        _name.Text = name;
        _icon.Text = glyph;
        _name.Opacity = _icon.Opacity = reachable ? 1 : 0.6;
        var upright = width < _narrow && height > width;
        var small = Math.Max(width, height) < _least || (!upright && width < _narrow);
        _name.Visibility = small ? Visibility.Collapsed : Visibility.Visible;
        _icon.Visibility = small ? Visibility.Visible : Visibility.Collapsed;
        _name.MaxLines = upright || height < 44 ? 1 : 2;

        // The text is laid out as wide as the box is high and then turned.
        _name.Width = Math.Max(0, (upright ? height : width) - (upright ? 6 : 12));
        _name.FontSize = upright ? 11 : 12;
        _name.Margin = upright ? new Thickness(-height, 0, -height, 0) : default;
        _name.RenderTransformOrigin = new Windows.Foundation.Point(0.5, 0.5);
        _name.RenderTransform = upright ? new RotateTransform { Angle = -90 } : null;
    }

    /// <inheritdoc/>
    protected override AutomationPeer OnCreateAutomationPeer() => new DeviceBoxPeer(this);

    private sealed partial class DeviceBoxPeer(DeviceBox owner) : FrameworkElementAutomationPeer(owner)
    {
        protected override AutomationControlType GetAutomationControlTypeCore() => AutomationControlType.Custom;

        protected override string GetLocalizedControlTypeCore() => ((DeviceBox)Owner).KindName;

        protected override string GetClassNameCore() => nameof(DeviceBox);

        protected override bool IsKeyboardFocusableCore() => true;
    }
}
