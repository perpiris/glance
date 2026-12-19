namespace Glance.App.ViewModels;

/// <summary>
/// 1 file type in a save dialog, for example "CSV" and ".csv".
/// </summary>
public sealed record FileTypeChoice(string Label, string Extension);