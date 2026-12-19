namespace Glance.Core.Query;

/// <summary>
/// The result of a batch whose rows are all read.
/// </summary>
/// <param name="Columns">The columns. Empty if the batch returns no rows.</param>
/// <param name="Rows">All rows. A database <c>NULL</c> is <see langword="null"/>.</param>
/// <param name="RecordsAffected">The rows that the batch changed, or -1 for a <c>SELECT</c>.</param>
public sealed record StatementResult(IReadOnlyList<ResultColumn> Columns, IReadOnlyList<object?[]> Rows, int RecordsAffected);