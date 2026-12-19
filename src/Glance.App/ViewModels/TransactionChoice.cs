namespace Glance.App.ViewModels;

/// <summary>
/// The answer of the user for a transaction that is not committed.
/// </summary>
public enum TransactionChoice
{
    Commit,
    Rollback,
    Cancel,
}