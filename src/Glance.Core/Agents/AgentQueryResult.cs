using Glance.Core.Query;

namespace Glance.Core.Agents;

/// <summary>
/// The result of an agent query.
/// </summary>
/// <param name="Columns">The columns. Empty if the statement returns no rows.</param>
/// <param name="Rows">The rows, at most <see cref="AgentLimits.MaxRows"/>.</param>
/// <param name="IsTruncated"><see langword="true"/> if the result had more rows than <paramref name="Rows"/>.</param>
public sealed record AgentQueryResult(IReadOnlyList<ResultColumn> Columns, IReadOnlyList<object?[]> Rows, bool IsTruncated);