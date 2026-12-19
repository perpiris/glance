namespace Glance.Core.Sql;

public enum SqlTokenKind
{
    Whitespace,

    /// <summary>
    /// A <c>--</c> line comment or a <c>/* */</c> block comment.
    /// </summary>
    Comment,

    /// <summary>
    /// A text literal in single quotes.
    /// </summary>
    StringLiteral,

    /// <summary>
    /// A name in double quotes, square brackets or backticks.
    /// </summary>
    QuotedIdentifier,

    Number,

    /// <summary>
    /// A keyword or a name that is not quoted. The tokenizer does not separate them.
    /// </summary>
    Word,

    /// <summary>
    /// Any other character: an operator, a parenthesis, a comma, a semicolon or a parameter prefix.
    /// </summary>
    Symbol,
}