using System.Globalization;
using System.Text;
using System.Text.Json;

using Glance.Core.Providers;
using Glance.Core.Query;

namespace Glance.Core.Export;

/// <summary>
/// Writes rows of a result as CSV, JSON or SQL <c>INSERT</c> statements.
/// Numbers use the invariant culture, so a file does not depend on the settings of the user.
/// </summary>
public static class DataExport
{
    private static readonly Encoding Utf8WithoutBom = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);

    /// <summary>
    /// Writes CSV as in RFC 4180: a header row, commas, CRLF line ends. A field with a comma, a quote or a line end is quoted.
    /// <c>NULL</c> is an empty field, and a blob is Base64 text.
    /// </summary>
    public static async Task WriteCsvAsync(Stream stream, IReadOnlyList<ResultColumn> columns, IEnumerable<IReadOnlyList<object?>> rows, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(columns);
        ArgumentNullException.ThrowIfNull(rows);

        await using StreamWriter writer = new(stream, Utf8WithoutBom, leaveOpen: true) { NewLine = "\r\n" };
        await writer.WriteLineAsync(string.Join(',', columns.Select(c => QuoteCsv(c.Name))));
        foreach (IReadOnlyList<object?> row in rows)
        {
            cancellationToken.ThrowIfCancellationRequested();
            await writer.WriteLineAsync(string.Join(',', row.Select(v => QuoteCsv(FormatText(v)))));
        }
    }

    /// <summary>
    /// Writes a JSON array with 1 object for each row. The column names are the property names.
    /// A blob is a Base64 string.
    /// </summary>
    public static async Task WriteJsonAsync(Stream stream, IReadOnlyList<ResultColumn> columns, IEnumerable<IReadOnlyList<object?>> rows, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(columns);
        ArgumentNullException.ThrowIfNull(rows);

        await using Utf8JsonWriter writer = new(stream, new JsonWriterOptions { Indented = true });
        writer.WriteStartArray();
        foreach (IReadOnlyList<object?> row in rows)
        {
            cancellationToken.ThrowIfCancellationRequested();
            writer.WriteStartObject();
            for (int i = 0; i < columns.Count; i++)
            {
                writer.WritePropertyName(columns[i].Name);
                WriteJsonValue(writer, row[i]);
            }

            writer.WriteEndObject();

            // Write in parts, so a large result does not stay in the buffer of the writer.
            if (writer.BytesPending > 64 * 1024)
            {
                await writer.FlushAsync(cancellationToken);
            }
        }

        writer.WriteEndArray();
        await writer.FlushAsync(cancellationToken);
    }

    /// <summary>
    /// Writes 1 <c>INSERT</c> statement for each row, with the quoting and literals of the provider.
    /// </summary>
    public static async Task WriteInsertsAsync(
        Stream stream,
        IDatabaseProvider provider,
        string table,
        IReadOnlyList<ResultColumn> columns,
        IEnumerable<IReadOnlyList<object?>> rows,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(provider);
        ArgumentNullException.ThrowIfNull(columns);
        ArgumentNullException.ThrowIfNull(rows);

        string prefix = $"INSERT INTO {provider.QuoteIdentifier(table)} ({string.Join(", ", columns.Select(c => provider.QuoteIdentifier(c.Name)))}) VALUES (";
        await using StreamWriter writer = new(stream, Utf8WithoutBom, leaveOpen: true);
        foreach (IReadOnlyList<object?> row in rows)
        {
            cancellationToken.ThrowIfCancellationRequested();
            await writer.WriteLineAsync($"{prefix}{string.Join(", ", row.Select(provider.FormatLiteral))});");
        }
    }

    private static void WriteJsonValue(Utf8JsonWriter writer, object? value)
    {
        switch (value)
        {
            case null:
                writer.WriteNullValue();
                break;
            case bool flag:
                writer.WriteBooleanValue(flag);
                break;
            case long number:
                writer.WriteNumberValue(number);
                break;
            case int number:
                writer.WriteNumberValue(number);
                break;
            case decimal number:
                writer.WriteNumberValue(number);
                break;
            case double number when double.IsFinite(number):
                writer.WriteNumberValue(number);
                break;
            case byte[] bytes:
                writer.WriteBase64StringValue(bytes);
                break;
            default:
                // JSON has no infinity or NaN, so these are strings, as are all other types.
                writer.WriteStringValue(FormatText(value));
                break;
        }
    }

    private static string FormatText(object? value)
    {
        return value switch
        {
            null => "",
            byte[] bytes => Convert.ToBase64String(bytes),
            IFormattable formattable => formattable.ToString(null, CultureInfo.InvariantCulture),
            _ => value.ToString() ?? "",
        };
    }

    private static string QuoteCsv(string text)
    {
        return text.AsSpan().IndexOfAny(",\"\r\n") >= 0 ? $"\"{text.Replace("\"", "\"\"", StringComparison.Ordinal)}\"" : text;
    }
}