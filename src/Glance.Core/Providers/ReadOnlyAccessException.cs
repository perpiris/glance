namespace Glance.Core.Providers;

/// <summary>
/// A provider cannot give a read-only connection: no read-only login is saved, or the login can write.
/// </summary>
public sealed class ReadOnlyAccessException : Exception
{
    public ReadOnlyAccessException()
    {
    }

    public ReadOnlyAccessException(string message)
        : base(message)
    {
    }

    public ReadOnlyAccessException(string message, Exception innerException)
        : base(message, innerException)
    {
    }
}