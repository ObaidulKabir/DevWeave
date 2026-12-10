using DevWeave.Domain.Coordination;
using DevWeave.Domain.Identity;
using DevWeave.Domain.Projects;

namespace DevWeave.Domain.Tests.Coordination;

/// <summary>The branch that belongs to a lease, the files its scope stands for, and when it ended (ADR-003, controls A to C).</summary>
public sealed class LeaseRulesTests
{
    [Theory]
    [InlineData("W-12", "pkg", "devweave/W-12-")]
    [InlineData("W-12,W-13", "pkg", "devweave/W-12-W-13-")]
    [InlineData("W-1,W-2,W-3,W-4", "Check out!", "devweave/Check-out-")]
    [InlineData("", "a..b ~^:?*[\\ c.lock", "devweave/a.b-c.lock-")]
    [InlineData("ক-৭", "pkg", "devweave/work-")]
    public void A_lease_has_a_branch_that_names_its_work(string keys, string package, string starts)
    {
        var id = LeaseId.New();
        var branch = LeaseBranches.NameFor(id, keys.Split(',', StringSplitOptions.RemoveEmptyEntries), package);
        Assert.Equal(starts + id.Value.ToString("N")[..8], branch);
        Assert.True(LeaseBranches.LooksLikeOne(branch));
        Assert.True(LeaseBranches.NameFor(id, [], new string('a', 500)).Length < 120);
    }

    [Theory]
    [InlineData("src/Shop", "src/Shop/Cart.cs", true)]
    [InlineData("./src/Shop/", "src/shop/Cart.cs", true)]
    [InlineData("src/Shop", "src/Shopping/Cart.cs", false)]
    [InlineData("src/Shop, README.md", "README.md", true)]
    [InlineData("src/**", "src/a/b/c.cs", true)]
    [InlineData("**/*.cs", "Program.cs", true)]
    [InlineData("**/*.cs", "web/app.ts", false)]
    [InlineData("src/*/Cart.cs", "src/Shop/Cart.cs", true)]
    [InlineData("src/*/Cart.cs", "src/Shop/Old/Cart.cs", false)]
    [InlineData("*", "anything/at/all.cs", true)]
    [InlineData("docs", "docs/guide.md", true)]
    public void A_scope_stands_for_files_and_folders(string scope, string path, bool inside)
    {
        var answer = LeaseScope.Compare(scope, [path]);
        Assert.Equal(inside ? [] : [path], answer.Outside);
        Assert.True(answer.Certain);
    }

    [Theory]
    [InlineData("checkout")]
    [InlineData("the order page")]
    [InlineData("src/Shop, and its tests")]
    public void A_word_for_an_area_says_nothing_certain_about_files(string scope) =>
        Assert.False(LeaseScope.Compare(scope, ["src/Pay/Card.cs"]).Certain);

    [Fact]
    public void A_lease_that_ran_out_ended_then_and_not_when_somebody_noticed()
    {
        static TaskLease Take(TimeSpan duration) => TaskLease.Acquire(TenantId.New(), ProjectId.New(), WorkPackageId.New(), RuntimeId.New(), "src", 1, duration);

        var late = Take(TimeSpan.FromMinutes(-30));
        Assert.Equal(late.ExpiresAt, late.EndsAt);
        late.Expire();
        Assert.Equal(late.ExpiresAt, late.EndedAt);

        var early = Take(TimeSpan.FromHours(1));
        early.Release(1);
        Assert.InRange(early.EndsAt!.Value, DateTimeOffset.UtcNow.AddMinutes(-1), DateTimeOffset.UtcNow);
    }
}
