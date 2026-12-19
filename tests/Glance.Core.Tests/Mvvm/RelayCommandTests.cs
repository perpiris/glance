using Glance.Core.Mvvm;

using Xunit;

namespace Glance.Core.Tests.Mvvm;

public class RelayCommandTests
{
    [Fact]
    public void ExecuteCallsTheAction()
    {
        int calls = 0;
        RelayCommand command = new(() => calls++);

        command.Execute(null);

        Assert.Equal(1, calls);
    }

    [Fact]
    public void CanExecuteIsTrueWithoutAPredicate()
    {
        RelayCommand command = new(() => { });

        Assert.True(command.CanExecute(null));
    }

    [Fact]
    public void ExecuteDoesNothingWhenThePredicateIsFalse()
    {
        int calls = 0;
        RelayCommand command = new(() => calls++, () => false);

        command.Execute(null);

        Assert.False(command.CanExecute(null));
        Assert.Equal(0, calls);
    }

    [Fact]
    public void NotifyCanExecuteChangedRaisesCanExecuteChanged()
    {
        RelayCommand command = new(() => { });
        int count = 0;
        command.CanExecuteChanged += (_, _) => count++;

        command.NotifyCanExecuteChanged();

        Assert.Equal(1, count);
    }

    [Fact]
    public void ConstructorThrowsWhenTheActionIsNull()
    {
        Assert.Throws<ArgumentNullException>(() => new RelayCommand(null!));
    }
}