namespace Glance.App.ViewModels;

/// <summary>
/// The state that the status bar of a query tab shows with its color and icon.
/// </summary>
public enum QueryStatusKind
{
    None,
    Running,
    Success,
    Error,
    Cancelled,
}