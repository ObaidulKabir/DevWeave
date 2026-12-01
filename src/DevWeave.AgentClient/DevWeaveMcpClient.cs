using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;

namespace DevWeave.AgentClient;

/// <summary>A tool call the control plane refused. <see cref="Kind"/> is the machine-readable reason, for example "conflict".</summary>
public sealed class DevWeaveMcpException(int code, string kind, string message) : Exception(message)
{
    public int Code { get; } = code;
    public string Kind { get; } = kind;
    /// <summary>True for -32009: the item changed or the claim is no longer yours. Stop working on it.</summary>
    public bool IsConflict => Kind == "conflict" || Code == -32009;
}

/// <summary>
/// Calls the project MCP endpoint (POST /tenants/{tenant}/projects/{project}/mcp/rpc) as one agent. The caller owns the
/// HttpClient: set BaseAddress and the bearer token before handing it over.
/// </summary>
public sealed class DevWeaveMcpClient
{
    private readonly HttpClient _http;
    private readonly string _route;
    private int _nextId;

    public DevWeaveMcpClient(HttpClient http, Guid tenantId, Guid projectId, string? runtimeId = null)
    {
        _http = http;
        _route = $"tenants/{tenantId}/projects/{projectId}/mcp/rpc";
        RuntimeId = runtimeId;
    }

    public string? RuntimeId { get; }

    public static HttpClient CreateHttpClient(Uri baseAddress, string agentToken)
    {
        var http = new HttpClient { BaseAddress = baseAddress };
        http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", agentToken);
        return http;
    }

    /// <summary>Calls one tool and returns its payload (the structured content), or throws <see cref="DevWeaveMcpException"/>.</summary>
    public async Task<JsonElement> CallToolAsync(string tool, object? arguments = null, CancellationToken ct = default)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, _route)
        {
            Content = JsonContent.Create(new
            {
                jsonrpc = "2.0",
                id = Interlocked.Increment(ref _nextId),
                method = "tools/call",
                @params = new { name = tool, arguments = arguments ?? new { } },
            }),
        };
        if (RuntimeId is not null)
            request.Headers.Add("X-Runtime-Id", RuntimeId);

        using var response = await _http.SendAsync(request, ct);
        var document = await response.Content.ReadFromJsonAsync<JsonDocument>(ct)
            ?? throw new DevWeaveMcpException(-32603, "empty-response", $"{tool} returned no body.");
        var root = document.RootElement.Clone();
        document.Dispose();

        if (root.TryGetProperty("error", out var error))
        {
            var kind = error.TryGetProperty("data", out var data) && data.TryGetProperty("kind", out var k)
                ? k.GetString() ?? "error" : "error";
            throw new DevWeaveMcpException(
                error.TryGetProperty("code", out var code) ? code.GetInt32() : -32603,
                kind,
                error.TryGetProperty("message", out var message) ? message.GetString() ?? tool : tool);
        }

        var result = root.GetProperty("result");
        return result.TryGetProperty("structuredContent", out var structured) ? structured.Clone() : result.Clone();
    }
}
