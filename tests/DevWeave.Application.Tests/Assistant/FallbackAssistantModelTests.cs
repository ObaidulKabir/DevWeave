using DevWeave.Application.Assistant;

namespace DevWeave.Application.Tests.Assistant;

public class FallbackAssistantModelTests
{
    private sealed class StubModel(string provider, Func<Task<AssistantModelResult>>? onComplete = null) : IAssistantModel
    {
        public string ProviderName => provider;
        public int Calls { get; private set; }
        public AssistantProviderException? Failure { get; set; }

        public Task<AssistantModelResult> CompleteAsync(AssistantModelRequest request, CancellationToken ct = default)
        {
            Calls++;
            if (Failure is { } failure) throw failure;
            return onComplete?.Invoke() ?? Task.FromResult(new AssistantModelResult(provider, "default-model", "ok", "end_turn",
                new AssistantTokenUsage(1, 1, 0, 0)));
        }
    }

    private static AssistantModelRequest Request() => new("system", [new AssistantMessage(AssistantMessageRole.User, "hi")], 16);

    [Fact]
    public async Task With_no_secondary_configured_it_behaves_exactly_like_the_primary_alone()
    {
        var primary = new StubModel("anthropic");
        var model = new FallbackAssistantModel(primary, secondary: null);

        var result = await model.CompleteAsync(Request());

        Assert.Equal("anthropic", result.Provider);
        Assert.Null(result.FailedOverFrom);
        Assert.Equal("anthropic", model.ProviderName);
    }

    [Fact]
    public async Task When_the_secondary_is_configured_a_successful_primary_never_touches_it()
    {
        var primary = new StubModel("anthropic");
        var secondary = new StubModel("openai");
        var model = new FallbackAssistantModel(primary, secondary);

        var result = await model.CompleteAsync(Request());

        Assert.Equal("anthropic", result.Provider);
        Assert.Null(result.FailedOverFrom);
        Assert.Equal(1, primary.Calls);
        Assert.Equal(0, secondary.Calls);
    }

    [Fact]
    public async Task A_failed_primary_falls_over_and_the_result_names_why()
    {
        var primary = new StubModel("anthropic") { Failure = new AssistantProviderException(AssistantProviderFailure.Rejected, "out of credit") };
        var secondary = new StubModel("openai");
        var model = new FallbackAssistantModel(primary, secondary);

        var result = await model.CompleteAsync(Request());

        Assert.Equal("openai", result.Provider);
        Assert.Equal(1, primary.Calls);
        Assert.Equal(1, secondary.Calls);
        Assert.NotNull(result.FailedOverFrom);
        Assert.Contains("anthropic", result.FailedOverFrom, StringComparison.Ordinal);
        Assert.Contains("out of credit", result.FailedOverFrom, StringComparison.Ordinal);
    }

    [Fact]
    public async Task When_both_fail_the_thrown_error_names_both_and_keeps_the_secondarys_failure_kind()
    {
        var primary = new StubModel("anthropic") { Failure = new AssistantProviderException(AssistantProviderFailure.RateLimited, "primary busy") };
        var secondary = new StubModel("openai") { Failure = new AssistantProviderException(AssistantProviderFailure.Unavailable, "secondary down") };
        var model = new FallbackAssistantModel(primary, secondary);

        var thrown = await Assert.ThrowsAsync<AssistantProviderException>(() => model.CompleteAsync(Request()));

        Assert.Equal(AssistantProviderFailure.Unavailable, thrown.Failure);
        Assert.Contains("anthropic", thrown.Message, StringComparison.Ordinal);
        Assert.Contains("primary busy", thrown.Message, StringComparison.Ordinal);
        Assert.Contains("openai", thrown.Message, StringComparison.Ordinal);
        Assert.Contains("secondary down", thrown.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_failure_that_is_not_an_AssistantProviderException_is_never_caught_for_failover()
    {
        // Anything other than the provider port's own exception type is a bug, not "the provider said no" - it must
        // propagate as-is rather than being silently absorbed into a failover attempt.
        var primary = new StubModel("anthropic", onComplete: () => throw new InvalidOperationException("bug"));
        var secondary = new StubModel("openai");
        var model = new FallbackAssistantModel(primary, secondary);

        await Assert.ThrowsAsync<InvalidOperationException>(() => model.CompleteAsync(Request()));
        Assert.Equal(0, secondary.Calls);
    }
}
