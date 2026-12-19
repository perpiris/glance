using Glance.Core.Mvvm;

using Xunit;

namespace Glance.Core.Tests.Mvvm;

public class ObservableObjectTests
{
    [Fact]
    public void SetPropertyRaisesPropertyChangedWithThePropertyName()
    {
        Person person = new();
        List<string?> changed = [];
        person.PropertyChanged += (_, e) => changed.Add(e.PropertyName);

        person.Name = "Anna";

        Assert.Equal("Anna", person.Name);
        Assert.Equal([nameof(Person.Name)], changed);
    }

    [Fact]
    public void SetPropertyDoesNotRaisePropertyChangedWhenTheValueIsEqual()
    {
        Person person = new() { Name = "Anna" };
        int count = 0;
        person.PropertyChanged += (_, _) => count++;

        person.Name = "Anna";

        Assert.Equal(0, count);
    }

    [Fact]
    public void SetPropertyReturnsWhetherTheValueChanged()
    {
        Person person = new();

        Assert.True(person.ChangeAge(30));
        Assert.False(person.ChangeAge(30));
    }

    private sealed class Person : ObservableObject
    {
        public string Name
        {
            get;
            set => SetProperty(ref field, value);
        } = "";

        private int _age;

        public int Age => _age;

        public bool ChangeAge(int value)
        {
            return SetProperty(ref _age, value, nameof(Age));
        }
    }
}