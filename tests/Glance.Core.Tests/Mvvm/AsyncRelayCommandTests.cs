using Glance.Core.Mvvm;

using Xunit;

namespace Glance.Core.Tests.Mvvm;

public class AsyncRelayCommandTests
{
    [Fact]
    public async Task IsRunningIsTrueOnlyWhileTheActionRuns()
    {
        TaskCompletionSource gate = new();
        AsyncRelayCommand command = new(_ => gate.Task);

        Task run = command.ExecuteAsync();

        Assert.True(command.IsRunning);
        Assert.False(command.CanExecute(null));
        Assert.True(command.CancelCommand.CanExecute(null));

        gate.SetResult();
        await run;

        Assert.False(command.IsRunning);
        Assert.True(command.CanExecute(null));
        Assert.False(command.CancelCommand.CanExecute(null));
    }

    [Fact]
    public async Task ExecuteAsyncDoesNotStartASecondRunWhileRunning()
    {
        TaskCompletionSource gate = new();
        int calls = 0;
        AsyncRelayCommand command = new(_ =>
        {
            calls++;
            return gate.Task;
        });

        Task first = command.ExecuteAsync();
        await command.ExecuteAsync();
        gate.SetResult();
        await first;

        Assert.Equal(1, calls);
    }

    [Fact]
    public async Task CancelStopsTheActionWithoutAnException()
    {
        AsyncRelayCommand command = new(ct => Task.Delay(Timeout.Infinite, ct));

        Task run = command.ExecuteAsync();
        command.Cancel();
        await run;

        Assert.False(command.IsRunning);
    }

    [Fact]
    public async Task ExecuteAsyncThrowsTheExceptionOfTheAction()
    {
        AsyncRelayCommand command = new(_ => throw new InvalidOperationException("failed"));

        await Assert.ThrowsAsync<InvalidOperationException>(command.ExecuteAsync);

        Assert.False(command.IsRunning);
    }

    [Fact]
    public async Task OperationCanceledExceptionWithoutCancelIsNotHidden()
    {
        AsyncRelayCommand command = new(_ => throw new OperationCanceledException());

        await Assert.ThrowsAsync<OperationCanceledException>(command.ExecuteAsync);
    }

    [Fact]
    public async Task IsRunningRaisesPropertyChangedAndCanExecuteChanged()
    {
        AsyncRelayCommand command = new(_ => Task.CompletedTask);
        List<string?> changed = [];
        int canExecuteChanged = 0;
        command.PropertyChanged += (_, e) => changed.Add(e.PropertyName);
        command.CanExecuteChanged += (_, _) => canExecuteChanged++;

        await command.ExecuteAsync();

        Assert.Equal([nameof(AsyncRelayCommand.IsRunning), nameof(AsyncRelayCommand.IsRunning)], changed);
        Assert.Equal(2, canExecuteChanged);
    }
}