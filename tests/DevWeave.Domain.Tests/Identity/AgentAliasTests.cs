using DevWeave.Domain.Identity;

namespace DevWeave.Domain.Tests.Identity;

public sealed class AgentAliasTests
{
    [Fact]
    public void AssignAlias_stores_a_trimmed_name_and_keeps_the_email()
    {
        var tenant = Tenant.Create("Alpha Corp");
        var agent = Principal.Create(tenant.Id, "builder@agents.devweave.local", PrincipalType.AiAgent);

        agent.AssignAlias("  Builder  ");

        Assert.Equal("Builder", agent.Alias);
        Assert.Equal("builder@agents.devweave.local", agent.Email);
        Assert.Throws<ArgumentException>(() => agent.AssignAlias(" "));
        Assert.Throws<ArgumentException>(() => agent.AssignAlias(new string('a', Principal.MaxAliasLength + 1)));
        Assert.Equal("Builder", agent.Alias);
        Assert.Equal("builder@agents.devweave.local", agent.Email);
    }
}
