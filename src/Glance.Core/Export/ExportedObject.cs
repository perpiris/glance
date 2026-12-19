using Glance.Core.Schema;

namespace Glance.Core.Export;

/// <summary>
/// A table or view with everything that a schema export needs.
/// </summary>
/// <param name="SchemaObject">The table or view.</param>
/// <param name="Details">The columns, foreign keys, indexes and triggers.</param>
/// <param name="Ddl">The SQL that creates the object, its indexes and its triggers.</param>
public sealed record ExportedObject(SchemaObject SchemaObject, ObjectDetails Details, string Ddl);