using System.Windows.Input;

namespace Glance.Core.Mvvm;

/// <summary>
/// An asynchronous <see cref="ICommand"/> that can be cancelled.
/// </summary>
/// <remarks>
/// Only 1 run at a time: <see cref="CanExecute"/> returns <see langword="false"/> while the command runs.
/// If the action throws <see cref="OperationCanceledException"/> after <see cref="Cancel"/>, the run ends normally.
/// Other exceptions go to the caller of <see cref="ExecuteAsync"/>. When the UI calls <see cref="Execute"/>,
/// they go to the app's unhandled-exception handler.
/// </remarks>
public sealed class AsyncRelayCommand : ObservableObject, ICommand
{
    private readonly Func<CancellationToken, Task> _execute;
    private readonly Func<bool>? _canExecute;
    private CancellationTokenSource? _cancellation;

    public AsyncRelayCommand(Func<CancellationToken, Task> execute, Func<bool>? canExecute = null)
    {
        ArgumentNullException.ThrowIfNull(execute);
        _execute = execute;
        _canExecute = canExecute;
        CancelCommand = new RelayCommand(Cancel, () => IsRunning);
    }

    public event EventHandler? CanExecuteChanged;

    /// <summary>
    /// <see langword="true"/> while the action runs.
    /// </summary>
    public bool IsRunning
    {
        get;
        private set
        {
            if (SetProperty(ref field, value))
            {
                NotifyCanExecuteChanged();
                CancelCommand.NotifyCanExecuteChanged();
            }
        }
    }

    /// <summary>
    /// A command that calls <see cref="Cancel"/>. It can execute only while the action runs.
    /// </summary>
    public RelayCommand CancelCommand { get; }

    public bool CanExecute(object? parameter)
    {
        return !IsRunning && (_canExecute?.Invoke() ?? true);
    }

    public async void Execute(object? parameter)
    {
        await ExecuteAsync();
    }

    /// <summary>
    /// Runs the action. Does nothing if <see cref="CanExecute"/> returns <see langword="false"/>.
    /// </summary>
    public async Task ExecuteAsync()
    {
        if (!CanExecute(null))
        {
            return;
        }

        using CancellationTokenSource cancellation = new();
        _cancellation = cancellation;
        IsRunning = true;
        try
        {
            await _execute(cancellation.Token);
        }
        catch (OperationCanceledException) when (cancellation.IsCancellationRequested)
        {
            // The run was cancelled. This is not an error.
        }
        finally
        {
            _cancellation = null;
            IsRunning = false;
        }
    }

    /// <summary>
    /// Asks the running action to stop. Does nothing if the command does not run.
    /// </summary>
    public void Cancel()
    {
        _cancellation?.Cancel();
    }

    /// <summary>
    /// Raises <see cref="CanExecuteChanged"/>. Call this when the result of the predicate can change.
    /// </summary>
    public void NotifyCanExecuteChanged()
    {
        CanExecuteChanged?.Invoke(this, EventArgs.Empty);
    }
}