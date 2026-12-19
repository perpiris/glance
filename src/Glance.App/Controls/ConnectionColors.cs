using Glance.Core.Settings;

using Microsoft.UI;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media;

namespace Glance.App.Controls;

/// <summary>
/// The brushes of the connection colors, for x:Bind functions.
/// </summary>
public static class ConnectionColors
{
    // The Windows accent colors, which are readable in the light and the dark theme.
    private static readonly Dictionary<ConnectionColor, Brush> Brushes = new()
    {
        [ConnectionColor.Red] = new SolidColorBrush(ColorHelper.FromArgb(255, 0xE8, 0x11, 0x23)),
        [ConnectionColor.Orange] = new SolidColorBrush(ColorHelper.FromArgb(255, 0xF7, 0x63, 0x0C)),
        [ConnectionColor.Yellow] = new SolidColorBrush(ColorHelper.FromArgb(255, 0xFF, 0xB9, 0x00)),
        [ConnectionColor.Green] = new SolidColorBrush(ColorHelper.FromArgb(255, 0x16, 0xC6, 0x0C)),
        [ConnectionColor.Blue] = new SolidColorBrush(ColorHelper.FromArgb(255, 0x00, 0x78, 0xD4)),
        [ConnectionColor.Purple] = new SolidColorBrush(ColorHelper.FromArgb(255, 0x88, 0x17, 0x98)),
    };

    public static Brush? ToBrush(ConnectionColor color)
    {
        return Brushes.GetValueOrDefault(color);
    }

    public static Visibility ToVisibility(ConnectionColor color)
    {
        return color == ConnectionColor.None ? Visibility.Collapsed : Visibility.Visible;
    }
}