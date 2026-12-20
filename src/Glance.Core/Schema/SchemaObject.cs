namespace Glance.Core.Schema;

/// <summary>
/// A table or a view.
/// </summary>
/// <param name="Name">The name of the object, without the schema.</param>
/// <param name="Kind">Table or view.</param>
/// <param name="Schema">The schema that contains the object, for example <c>dbo</c>. <see langword="null"/> for SQLite, which has no schemas.</param>
public sealed record SchemaObject(string Name, SchemaObjectKind Kind, string? Schema = null);