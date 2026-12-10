using System.Diagnostics;
using System.Text;
using DevWeave.Application.Abstractions;
using DevWeave.Infrastructure.Storage;

namespace DevWeave.Api.IntegrationTests.Storage;

/// <summary>
/// What the shared content policy takes for a key and what it leaves alone. The keys are made up, and written as prefix and rest
/// so that secret scanners do not take this file for a leak.
/// </summary>
public sealed class ContentInspectorTests
{
    private const string Mixed = "aB3dE5fG7hJ9kL1mN3pQ5rS7tU9vW1xY3zA5";

    public static TheoryData<string, string> Keys => new()
    {
        { "sk-", Mixed + "bC7dE9fG1hJ3" },
        { "sk-", "0123456789abcdef0123456789abcdef" },
        { "sk-", "proj-" + Mixed + "_" + Mixed + "-" + Mixed },
        { "sk-", "ant-api03-" + Mixed + "-" + Mixed },
        // Hyphens and underscores all over, so that nowhere 16 letters and digits stand in a row.
        { "sk-", "proj-" + string.Join('_', Enumerable.Repeat("aB3dE5fG-7hJ9kL1m", 6)) },
        { "ghp_", Mixed },
        { "AKIA", "IOSFODNN7EXAMPLE" },
        { "ASIA", "IOSFODNN7EXAMPLE" },
        { "AIza", "SyA1b2C3d4E5f6G7h8I9j0K_l2M3n4O5p6Q" },
        { "xoxb-", "123456789012-123456789012-aB3dE5fG7hJ9kL1mN3pQ5rS7" },
        { "xoxp-", "123456789012-123456789012-aB3dE5fG7hJ9kL1mN3pQ5rS7" },
        { "ya29.", "a0Af" + Mixed + "-" + Mixed },
    };

    [Theory]
    [InlineData("task-12")]
    [InlineData("risk-review")]
    [InlineData("Asia")]
    [InlineData("feature/task-w-2-pay")]
    [InlineData("desk-booking, disk-usage and TASK-12")]
    [InlineData("task-0123456789abcdef0123456789abcdef")]
    [InlineData("Customers in Asia, the Asian market and ASIA-PACIFIC")]
    [InlineData("ASIAPACIFIC")]
    [InlineData("feature/sk-learn-model-training")]
    [InlineData("Languages: sk-SK, cs-CZ")]
    [InlineData("A key starts with sk-, ghp_, AKIA, ASIA, AIza, xoxb- or ya29.")]
    [InlineData("""{"summary":"First line\ntask-12\nrisk-review","region":"Asia"}""")]
    public async Task Ordinary_words_pass(string text) =>
        Assert.Equal(ContentVerdict.Allow, (await InspectAsync(text)).Verdict);

    [Theory]
    [MemberData(nameof(Keys))]
    public async Task A_key_is_refused_wherever_it_stands(string prefix, string rest)
    {
        var key = prefix + rest;
        string[] texts =
        [
            key,
            $"Use {key}, it works for every task-12 in Asia.",
            $"The key is:{key}.",
            $"https://api.example.com/v1/models?key={key}&page=2",
            $"https://api.example.com/v1/models?q=key%3D{key}",
            $"feature/w-1-{key}",
            $"feature/w_1_{key}",
            $$"""{"token":"{{key}}"}""",
            $$"""{"summary":"The key:\n{{key}}\nDo not share it."}""",
            $$"""{"summary":"The key is "{{key}}"."}""",
            $"চাবি{key}",
        ];
        foreach (var text in texts)
        {
            var result = await InspectAsync(text);
            Assert.True(result.Verdict == ContentVerdict.Reject, text);
            Assert.Equal($"Secret marker '{prefix}' detected.", Assert.Single(result.Reasons));
        }
    }

    [Theory]
    [InlineData("-----begin rsa private key-----", "Secret marker '-----BEGIN RSA PRIVATE KEY-----' detected.")]
    [InlineData("Password=hunter2", "Credential assignment 'password=' detected.")]
    [InlineData("Postgres://db.example/shop", "Database connection string 'postgres://' detected.")]
    public async Task Everything_else_is_still_found_in_any_capitals(string text, string reason)
    {
        var result = await InspectAsync(text);
        Assert.Equal(ContentVerdict.Reject, result.Verdict);
        Assert.Equal(reason, Assert.Single(result.Reasons));
    }

    [Fact]
    public async Task Text_full_of_prefixes_does_not_slow_the_policy_down()
    {
        var almost = string.Concat(Enumerable.Repeat(string.Concat(Enumerable.Repeat("sk-", 20)) + " ", 20_000));
        var watch = Stopwatch.StartNew();
        Assert.Equal(ContentVerdict.Allow, (await InspectAsync(almost)).Verdict);
        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(10), $"It took {watch.Elapsed}.");
    }

    private static Task<ContentInspectionResult> InspectAsync(string text) =>
        new ContentInspector().InspectAsync(string.Empty, "text/plain", Encoding.UTF8.GetBytes(text));
}
