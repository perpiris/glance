using Glance.App.ViewModels;
using Glance.Core.Agents;
using Glance.Core.Editor;

using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media;

namespace Glance.App.Controls;

/// <summary>
/// The colors of the icons, for x:Bind functions. The brushes are in App.xaml and are the same in both themes.
/// </summary>
public static class IconColors
{
    public static Brush OfSchemaIcon(string glyph)
    {
        return Get(glyph switch
        {
            SchemaIcons.Database => "IconTealBrush",
            SchemaIcons.Folder => "IconAmberBrush",
            SchemaIcons.Schema => "IconTealBrush",
            SchemaIcons.Table => "IconBlueBrush",
            SchemaIcons.View => "IconPurpleBrush",
            SchemaIcons.PrimaryKey => "IconAmberBrush",
            SchemaIcons.Index => "IconGreenBrush",
            SchemaIcons.Trigger => "IconOrangeBrush",
            _ => "TextFillColorSecondaryBrush",
        });
    }

    public static Brush OfCompletion(CompletionKind kind)
    {
        return Get(kind switch
        {
            CompletionKind.Table => "IconBlueBrush",
            CompletionKind.View => "IconPurpleBrush",
            CompletionKind.Column => "IconTealBrush",
            _ => "IconOrangeBrush",
        });
    }

    /// <summary>
    /// Blocked, failed and stopped calls are red or orange, so they stand out in the Agent Activity view.
    /// </summary>
    public static Brush OfAuditStatus(AuditStatus status)
    {
        return Get(status switch
        {
            AuditStatus.Success => "IconGreenBrush",
            AuditStatus.Error or AuditStatus.Blocked => "IconRedBrush",
            AuditStatus.Timeout => "IconOrangeBrush",
            _ => "IconBlueBrush",
        });
    }

    public static string GlyphOfAuditStatus(AuditStatus status)
    {
        return status switch
        {
            AuditStatus.Success => "\uE73E",
            AuditStatus.Error => "\uEA39",
            AuditStatus.Blocked => "\uE72E",
            AuditStatus.Timeout => "\uE823",
            _ => "\uE916",
        };
    }

    /// <summary>
    /// A colored icon keeps its color when its button is disabled, so it gets lighter instead.
    /// </summary>
    public static double OpacityOf(bool isEnabled)
    {
        return isEnabled ? 1 : 0.4;
    }

    private static Brush Get(string key)
    {
        return (Brush)Application.Current.Resources[key];
    }
}