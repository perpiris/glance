using Glance.Core.Agents;
using Glance.Core.Query;

using Xunit;

namespace Glance.Core.Tests.Agents;

public sealed class AgentJsonTests
{
    [Fact]
    public void WriteConnectionsWritesTheNames()
    {
        Assert.Equal("""{"connections":["chinook.db","sales \u0022eu\u0022"]}""", AgentJson.WriteConnections(["chinook.db", "sales \"eu\""]));
    }

    [Fact]
    public void WriteQueryResultKeepsTheJsonTypes()
    {
        AgentQueryResult result = new(
            [new ResultColumn("id", "INTEGER"), new ResultColumn("price", "REAL"), new ResultColumn("name", "TEXT"), new ResultColumn("data", "BLOB")],
            [[1L, 0.99, "Rock", new byte[] { 1, 171 }], [2L, null, null, null]],
            IsTruncated: true);

        Assert.Equal(
            """{"columns":[{"name":"id","type":"INTEGER"},{"name":"price","type":"REAL"},{"name":"name","type":"TEXT"},{"name":"data","type":"BLOB"}],"rows":[[1,0.99,"Rock","X\u002701AB\u0027"],[2,null,null,null]],"rowCount":2,"truncated":true}""",
            AgentJson.WriteQueryResult(result));
    }

    [Fact]
    public void WriteQueryResultWithoutRowsHasEmptyLists()
    {
        Assert.Equal("""{"columns":[],"rows":[],"rowCount":0,"truncated":false}""", AgentJson.WriteQueryResult(new AgentQueryResult([], [], false)));
    }
}