using Fenpo.Core.Network;
using Fenpo.Core.Pairing;
using Microsoft.UI.Xaml;

namespace Fenpo.App.Helpers;

/// <summary>
/// Functions for x:Bind function bindings.
/// </summary>
public static class BindHelpers
{
    /// <summary>
    /// Negates a boolean.
    /// </summary>
    /// <param name="value">Value.</param>
    /// <returns>The opposite.</returns>
    public static bool Not(bool value) => !value;

    /// <summary>
    /// Visible when false.
    /// </summary>
    /// <param name="value">Value.</param>
    /// <returns>Collapsed when true, Visible when false.</returns>
    public static Visibility CollapsedWhen(bool value) => value ? Visibility.Collapsed : Visibility.Visible;

    /// <summary>
    /// Visible when the text is not empty.
    /// </summary>
    /// <param name="value">Text.</param>
    /// <returns>Visible or Collapsed.</returns>
    public static Visibility VisibleWhenText(string? value) => string.IsNullOrEmpty(value) ? Visibility.Collapsed : Visibility.Visible;

    /// <summary>
    /// Opacity for a status dot: full when on, faded when off.
    /// </summary>
    /// <param name="on">State.</param>
    /// <returns>Opacity.</returns>
    public static double DimWhenOff(bool on) => on ? 1.0 : 0.45;

    /// <summary>
    /// Visible on one screen of the pairing wizard.
    /// </summary>
    /// <param name="page">Screen shown.</param>
    /// <param name="name">Name of the screen the element belongs to.</param>
    /// <returns>Visible or Collapsed.</returns>
    public static Visibility OnPage(PairingPage page, string name) => page.ToString() == name ? Visibility.Visible : Visibility.Collapsed;

    /// <summary>
    /// Visible on every screen of the pairing wizard but one.
    /// </summary>
    /// <param name="page">Screen shown.</param>
    /// <param name="name">Name of the screen without the element.</param>
    /// <returns>Visible or Collapsed.</returns>
    public static Visibility NotOnPage(PairingPage page, string name) => page.ToString() == name ? Visibility.Collapsed : Visibility.Visible;

    /// <summary>
    /// Visible when a step without the app has help to show; the code screen has its own place for it.
    /// </summary>
    /// <param name="page">Screen shown.</param>
    /// <param name="help">Help text.</param>
    /// <returns>Visible or Collapsed.</returns>
    public static Visibility StepHelp(PairingPage page, string? help) => page == PairingPage.Code ? Visibility.Collapsed : VisibleWhenText(help);

    /// <summary>
    /// Visible when a line of the connection check came out one way. The marks are overlaid shapes so each can use theme
    /// resources.
    /// </summary>
    /// <param name="state">How it came out.</param>
    /// <param name="name">Name of the outcome the element is for.</param>
    /// <returns>Visible or Collapsed.</returns>
    public static Visibility InState(CheckState state, string name) => state.ToString() == name ? Visibility.Visible : Visibility.Collapsed;
}
