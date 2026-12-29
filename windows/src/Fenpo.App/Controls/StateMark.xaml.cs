using Fenpo.Core.Network;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace Fenpo.App.Controls;

/// <summary>
/// The round mark in front of a checked line: works, not needed, warning or broken.
/// </summary>
public sealed partial class StateMark : UserControl
{
    /// <summary>Identifies <see cref="State"/>.</summary>
    public static readonly DependencyProperty StateProperty = DependencyProperty.Register(nameof(State), typeof(CheckState), typeof(StateMark), new PropertyMetadata(CheckState.Neutral));

    /// <summary>
    /// Initializes a new instance of the <see cref="StateMark"/> class.
    /// </summary>
    public StateMark()
    {
        InitializeComponent();
    }

    /// <summary>Gets or sets the state.</summary>
    public CheckState State
    {
        get => (CheckState)GetValue(StateProperty);
        set => SetValue(StateProperty, value);
    }
}
