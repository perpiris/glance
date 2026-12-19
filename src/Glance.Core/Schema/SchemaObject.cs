namespace Glance.Core.Schema;

/// <summary>
/// A table or a view.
/// </summary>
public sealed record SchemaObject(string Name, SchemaObjectKind Kind);