namespace Glance.App.ViewModels;

/// <summary>
/// 1 row of a result set. <see langword="null"/> is a database <c>NULL</c>.
/// </summary>
public sealed record ResultRow(IReadOnlyList<object?> Values);