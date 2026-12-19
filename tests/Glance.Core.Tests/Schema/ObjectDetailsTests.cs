using Glance.Core.Schema;

using Xunit;

namespace Glance.Core.Tests.Schema;

public class ObjectDetailsTests
{
    [Fact]
    public void GetReferencesReturnsEveryForeignKeyOfAColumnWithoutCase()
    {
        ObjectDetails details = new(
            [],
            [
                new ForeignKeyInfo(["a", "b"], "parents", ["x", "y"]),
                new ForeignKeyInfo(["B"], "others", []),
            ],
            [],
            []);

        Assert.Equal(["parents.x"], details.GetReferences("a"));
        Assert.Equal(["parents.y", "others"], details.GetReferences("b"));
        Assert.Empty(details.GetReferences("c"));
    }
}