using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;

namespace Fenpo.App.Controls;

/// <summary>
/// The twelve keys of a phone, for menus on the other end of a call.
/// </summary>
public sealed partial class Keypad : Grid
{
    private const string _keys = "123456789*0#";

    /// <summary>
    /// Initializes a new instance of the <see cref="Keypad"/> class.
    /// </summary>
    public Keypad()
    {
        RowSpacing = 6;
        ColumnSpacing = 6;

        for (var i = 0; i < _keys.Length; i++)
        {
            if (i < 3)
            {
                ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            }

            if (i % 3 == 0)
            {
                RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            }

            var key = _keys[i];
            var button = new Button { Content = key.ToString(), Width = 56, Height = 44, FontSize = 16 };
            AutomationProperties.SetName(button, key.ToString());
            button.Click += (sender, e) => Pressed?.Invoke(this, key);
            SetColumn(button, i % 3);
            SetRow(button, i / 3);
            Children.Add(button);
        }
    }

    /// <summary>
    /// Raised with the key.
    /// </summary>
    public event EventHandler<char>? Pressed;
}
