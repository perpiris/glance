namespace Glance.Core.Schema;

/// <summary>
/// The schema objects of a database, sorted by name.
/// </summary>
public sealed record DatabaseSchema(IReadOnlyList<SchemaObject> Objects);