using System.Text;
using System.Text.Json.Serialization;
using DevWeave.Api.Endpoints;
using DevWeave.Api.Security;
using DevWeave.Api.Endpoints.Archives;
using DevWeave.Api.Endpoints.Integrations;
using DevWeave.Application;
using DevWeave.Infrastructure;
using DevWeave.Infrastructure.Persistence;
using DevWeave.Mcp.Protocol;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Authorization;
using Microsoft.EntityFrameworkCore;
using Microsoft.IdentityModel.Tokens;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddProblemDetails();

// A request the API cannot read is answered the same way in every environment: a 4xx that names the field. By
// default only Development throws (which surfaced as a 500) and other environments answer with an empty 400.
builder.Services.Configure<RouteHandlerOptions>(options => options.ThrowOnBadRequest = true);
builder.Services.AddExceptionHandler<DevWeave.Api.UnreadableRequestHandler>();
builder.Services.AddHealthChecks();

// Serialize contract enums as their names (e.g. "Human", "Active") rather than numeric literals.
builder.Services.ConfigureHttpJsonOptions(options =>
{
    options.SerializerOptions.Converters.Add(new JsonStringEnumConverter());
});

// Register application use cases.
builder.Services.AddApplication();

// How long claimed work may sit without progress before another agent takes it over, and before it goes to a
// person. Minutes may be fractional. An agent's own upper-bound estimate is its deadline: it is overdue at the
// deadline, taken over after OverdueGraceMinutes (15), and sent to a person after EscalateGraceMinutes (60) or two
// takeovers. StaleAfter/EscalateAfter (60 / 240) only apply to work claimed without an estimate.
var workClaims = builder.Configuration.GetSection("WorkClaims");
builder.Services.AddSingleton(new DevWeave.Application.Lifecycle.WorkClaimPolicy(
    TimeSpan.FromMinutes(workClaims.GetValue("StaleAfterMinutes", DevWeave.Application.Lifecycle.WorkClaimPolicy.Default.StaleAfter.TotalMinutes)),
    TimeSpan.FromMinutes(workClaims.GetValue("EscalateAfterMinutes", DevWeave.Application.Lifecycle.WorkClaimPolicy.Default.EscalateAfter.TotalMinutes)),
    workClaims.GetValue("MaxReclaims", DevWeave.Application.Lifecycle.WorkClaimPolicy.Default.MaxReclaims),
    TimeSpan.FromMinutes(workClaims.GetValue("OverdueGraceMinutes", 15d)),
    TimeSpan.FromMinutes(workClaims.GetValue("EscalateGraceMinutes", 60d)),
    TimeSpan.FromMinutes(workClaims.GetValue("MaxEstimateMinutes", 480d))));

// Register infrastructure layer (EF Core DbContext, adapters)
builder.Services.AddInfrastructure();
builder.Services.AddScoped<McpServer>();

// The DevWeave assistant. Prices and the billing margin come from configuration ("Assistant"), versioned by effective
// date. The primary provider key comes only from the environment (ANTHROPIC_API_KEY or Assistant__ApiKey); without
// one the assistant reports "not configured" instead of calling out. When "Assistant:Secondary" names a fallback
// model, a second gateway is built for it (key from OPENAI_API_KEY or Assistant__Secondary__ApiKey) and the two are
// composed behind one FallbackAssistantModel: every call tries the primary first and only reaches the fallback if
// the primary refuses for any reason, so an outage or an exhausted account on one provider does not stop the
// assistant. Without a configured secondary, behavior is exactly the single-provider gateway as before.
// Both registrations below read IConfiguration from the service provider rather than closing over
// builder.Configuration directly: WebApplicationFactory-based tests apply their configuration overrides (e.g.
// AddInMemoryCollection in ConfigureAppConfiguration) while the host is being built, which is after this file's
// top-level statements run but before the service provider is first used - so a value captured here at
// builder.Configuration would miss those overrides, while one resolved lazily from DI does not.
builder.Services.AddSingleton(sp => sp.GetRequiredService<IConfiguration>()
    .GetSection(DevWeave.Application.Assistant.AssistantOptions.Section)
    .Get<DevWeave.Application.Assistant.AssistantOptions>() ?? new DevWeave.Application.Assistant.AssistantOptions());
Microsoft.Extensions.DependencyInjection.Extensions.ServiceCollectionDescriptorExtensions.TryAddSingleton(builder.Services, TimeProvider.System);
builder.Services.AddSingleton<DevWeave.Application.Assistant.IAssistantModel>(sp =>
{
    var configuration = sp.GetRequiredService<IConfiguration>();
    var assistantOptions = sp.GetRequiredService<DevWeave.Application.Assistant.AssistantOptions>();

    var primaryAssistantModel = BuildAssistantGateway(
        assistantOptions.Provider, assistantOptions.Model, configuration, "Assistant:ApiKey");

    if (assistantOptions.Secondary is { IsConfigured: true } secondaryOptions)
    {
        var secondaryAssistantModel = BuildAssistantGateway(
            secondaryOptions.Provider, secondaryOptions.Model, configuration, "Assistant:Secondary:ApiKey");
        return new DevWeave.Application.Assistant.FallbackAssistantModel(primaryAssistantModel, secondaryAssistantModel);
    }

    return primaryAssistantModel;
});

// Which SDK client a gateway uses is driven entirely by its configured Provider name - "anthropic" or "openai" -
// not by whether it happens to be in the primary or secondary slot, so swapping Provider/Secondary.Provider in
// configuration (e.g. to run on OpenAI while the Anthropic account has no credit) picks the matching client and
// the matching model instead of feeding one provider's model name to the other's SDK.
static DevWeave.Application.Assistant.IAssistantModel BuildAssistantGateway(
    string provider, string model, IConfiguration configuration, string apiKeyConfigPath)
{
    var apiKey = configuration[apiKeyConfigPath] is { Length: > 0 } configuredKey
        ? configuredKey
        : Environment.GetEnvironmentVariable(provider switch
        {
            "anthropic" => "ANTHROPIC_API_KEY",
            "openai" => "OPENAI_API_KEY",
            _ => throw new InvalidOperationException(
                $"Unknown assistant provider '{provider}' in configuration. Supported providers: anthropic, openai."),
        });

    return provider switch
    {
        "anthropic" => new DevWeave.Infrastructure.Assistant.AnthropicAssistantModel(apiKey, model),
        "openai" => new DevWeave.Infrastructure.Assistant.OpenAiAssistantModel(apiKey, model),
        _ => throw new InvalidOperationException(
            $"Unknown assistant provider '{provider}' in configuration. Supported providers: anthropic, openai."),
    };
}

var oidcAuthority = builder.Configuration["Auth:Oidc:Authority"];
var oidcAudience = builder.Configuration["Auth:Oidc:Audience"];
var agentSigningKey = builder.Configuration["Auth:SigningKey"];
if (builder.Environment.IsProduction() &&
    (string.IsNullOrWhiteSpace(oidcAuthority) || string.IsNullOrWhiteSpace(oidcAudience)))
{
    throw new InvalidOperationException(
        "Auth:Oidc:Authority and Auth:Oidc:Audience must be configured in production.");
}
if (builder.Environment.IsProduction() &&
    (string.IsNullOrWhiteSpace(agentSigningKey) ||
     agentSigningKey.Length < 32 ||
     agentSigningKey.Contains("change-in-production", StringComparison.OrdinalIgnoreCase)))
{
    throw new InvalidOperationException(
        "Auth:SigningKey must be a production secret of at least 32 characters.");
}

// Human OIDC JWTs and credential-minted agent tokens share the Bearer header while using independent
// validation paths. OIDC providers must map the tenant_id, principal_id and principal_type claims.
builder.Services
    .AddAuthentication(options =>
    {
        options.DefaultAuthenticateScheme = ApiAuthenticationSchemes.SmartBearer;
        options.DefaultChallengeScheme = ApiAuthenticationSchemes.SmartBearer;
        options.DefaultForbidScheme = ApiAuthenticationSchemes.SmartBearer;
    })
    .AddPolicyScheme(
        ApiAuthenticationSchemes.SmartBearer,
        ApiAuthenticationSchemes.SmartBearer,
        options =>
        {
            options.ForwardDefaultSelector = context =>
            {
                var authorization = context.Request.Headers.Authorization.ToString();
                var token = authorization.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase)
                    ? authorization["Bearer ".Length..].Trim()
                    : string.Empty;
                return token.Count(character => character == '.') == 2
                    ? ApiAuthenticationSchemes.HumanOidc
                    : ApiAuthenticationSchemes.AgentBearer;
            };
        })
    .AddScheme<AuthenticationSchemeOptions, BearerTokenAuthenticationHandler>(
        BearerTokenAuthenticationHandler.SchemeName,
        _ => { })
    .AddJwtBearer(ApiAuthenticationSchemes.HumanOidc, options =>
    {
        options.MapInboundClaims = false;
        options.Events = new JwtBearerEvents
        {
            OnTokenValidated = context =>
            {
                var claims = context.Principal;
                var tenantId = claims?.FindFirst(AuthClaims.TenantId)?.Value;
                var principalId = claims?.FindFirst(AuthClaims.PrincipalId)?.Value;
                var principalType = claims?.FindFirst(AuthClaims.PrincipalType)?.Value;

                if (!Guid.TryParse(tenantId, out _) ||
                    !Guid.TryParse(principalId, out _) ||
                    !string.Equals(principalType, "Human", StringComparison.Ordinal))
                {
                    context.Fail("OIDC token is missing valid DevWeave human identity claims.");
                }

                return Task.CompletedTask;
            },
        };

        // Development pilot: when OIDC authority is empty, accept symmetrically signed human JWTs
        // minted by /auth/pilot/*. Production always requires a real OIDC authority.
        if (builder.Environment.IsDevelopment() && string.IsNullOrWhiteSpace(oidcAuthority))
        {
            var pilotSigningKey = builder.Configuration["Auth:SigningKey"]
                ?? throw new InvalidOperationException("Auth:SigningKey is required for Development pilot JWTs.");
            options.RequireHttpsMetadata = false;
            options.TokenValidationParameters = new TokenValidationParameters
            {
                ValidateIssuer = true,
                ValidIssuer = PilotHumanTokenService.Issuer,
                ValidateAudience = true,
                ValidAudience = string.IsNullOrWhiteSpace(oidcAudience)
                    ? PilotHumanTokenService.Audience
                    : oidcAudience,
                ValidateIssuerSigningKey = true,
                IssuerSigningKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(pilotSigningKey)),
                ValidateLifetime = true,
            };
        }
        else
        {
            options.Authority = oidcAuthority;
            options.Audience = oidcAudience;
            options.RequireHttpsMetadata = builder.Configuration.GetValue(
                "Auth:Oidc:RequireHttpsMetadata", defaultValue: true);
        }
    });

if (builder.Environment.IsDevelopment() && string.IsNullOrWhiteSpace(oidcAuthority))
{
    builder.Services.AddSingleton(new PilotHumanTokenService(
        builder.Configuration["Auth:SigningKey"]
            ?? throw new InvalidOperationException("Auth:SigningKey is required for Development pilot JWTs.")));
}
// Platform administrators are the people the server's settings name, not whoever a token says (ADR-006).
builder.Services.AddSingleton<IPlatformAdministrators, ConfiguredPlatformAdministrators>();
builder.Services.AddSingleton<IClaimsTransformation, PlatformAdministratorClaims>();
builder.Services.AddAuthorization(options =>
{
    var humanPolicy = new AuthorizationPolicyBuilder(ApiAuthenticationSchemes.SmartBearer)
        .RequireAuthenticatedUser()
        .RequireClaim(AuthClaims.PrincipalType, "Human")
        .Build();
    options.AddPolicy(ApiAuthorizationPolicies.Human, humanPolicy);
    options.AddPolicy(ApiAuthorizationPolicies.Agent,
        new AuthorizationPolicyBuilder(ApiAuthenticationSchemes.SmartBearer)
            .RequireAuthenticatedUser()
            .RequireClaim(AuthClaims.PrincipalType, "AiAgent")
            .Build());
    options.AddPolicy(ApiAuthorizationPolicies.PlatformAdministrator,
        new AuthorizationPolicyBuilder(ApiAuthenticationSchemes.SmartBearer)
            .RequireAuthenticatedUser()
            .RequireClaim(AuthClaims.PrincipalType, "Human")
            .RequireClaim("platform_admin", "true")
            .Build());
    options.FallbackPolicy = humanPolicy;
});

var app = builder.Build();

var connectionString = app.Configuration.GetConnectionString("DevWeave");
if (string.IsNullOrWhiteSpace(connectionString))
{
    throw new InvalidOperationException(
        "ConnectionStrings:DevWeave is required. Set it in the environment or appsettings for this host.");
}

// Compose and CI deploy rebuild containers but do not run `dotnet ef`. When enabled, the API applies
// pending migrations before it accepts traffic so registration can write tenants on a fresh volume.
// Prefer ConnectionStrings:DevWeaveMigrate (privileged) when the app connection uses role=devweave_app.
var migrateOnStartup = app.Configuration.GetValue(
    "Database:MigrateOnStartup",
    defaultValue: false);
if (migrateOnStartup)
{
    using var scope = app.Services.CreateScope();
    var db = scope.ServiceProvider.GetRequiredService<DevWeaveDbContext>();
    var migrateConnection = app.Configuration.GetConnectionString("DevWeaveMigrate");
    if (!string.IsNullOrWhiteSpace(migrateConnection))
        db.Database.SetConnectionString(migrateConnection);
    db.Database.Migrate();
}

app.UseExceptionHandler();

app.UseAuthentication();
app.UseMiddleware<TenantContextMiddleware>();
app.UseMiddleware<AgentKeyMiddleware>();
app.UseMiddleware<AgentStopMiddleware>();
app.UseMiddleware<TenantMembershipAuthorizationMiddleware>();
app.UseAuthorization();

// Root describes the host. The versioned REST surface is added module by module as bounded
// domains from SRS section 3.1 (Identity, Knowledge, Coordination, Commercial) come online.
app.MapGet("/", () => Results.Ok(new
{
    product = "DevWeave",
    role = "AI software delivery control plane",
    specification = "DWV-SRS-001 v1.5",
})).AllowAnonymous();

// Probe surface consumed by deployment checks and synthetic availability monitoring (SRS 12.2).
app.MapGet("/health/live", () => Results.Ok(new { status = "healthy" })).AllowAnonymous();
app.MapGet("/health/ready", async (DevWeaveDbContext db, CancellationToken ct) =>
{
    try
    {
        if (!await db.Database.CanConnectAsync(ct))
            return Results.Json(new { status = "not_ready", reason = "database" }, statusCode: StatusCodes.Status503ServiceUnavailable);

        var pending = await db.Database.GetPendingMigrationsAsync(ct);
        if (pending.Any())
            return Results.Json(new { status = "not_ready", reason = "migrations" }, statusCode: StatusCodes.Status503ServiceUnavailable);

        var lagCutoff = DateTimeOffset.UtcNow.AddMinutes(-5);
        var outboxLag = await db.OutboxMessages.CountAsync(
            message => message.ProcessedAt == null && message.PoisonedAt == null && message.OccurredAt <= lagCutoff,
            ct);
        var poisoned = await db.OutboxMessages.CountAsync(
            message => message.PoisonedAt != null && message.ProcessedAt == null,
            ct);
        if (outboxLag > 100)
            return Results.Json(
                new { status = "not_ready", reason = "outbox_lag", outboxLag, poisoned },
                statusCode: StatusCodes.Status503ServiceUnavailable);

        return Results.Ok(new { status = "ready", outboxLag, poisoned });
    }
    catch (Exception)
    {
        return Results.Json(new { status = "not_ready", reason = "database" }, statusCode: StatusCodes.Status503ServiceUnavailable);
    }
}).AllowAnonymous();

// Tenant and principal surface (SRS TEN-001..TEN-004).
app.MapIdentityEndpoints();
app.MapSupportAccessEndpoints();

// Project and lifecycle surface (SRS PRJ-001..PRJ-006, PRJ-009, LFC-001).
app.MapProjectEndpoints();
app.MapProjectionEndpoints();
app.MapWorkPlanningEndpoints();

// Knowledge item and revision surface (SRS KNW-001..KNW-013, REV-001..REV-008, BR-004..BR-009).
app.MapKnowledgeEndpoints();
app.MapKnowledgeQuestionEndpoints();
app.MapAssistantEndpoints();
app.MapPlanDesignEndpoints();
app.MapPlanImportEndpoints();

// Integration surface (SRS INT-001..INT-008).
app.MapIntegrationEndpoints();
app.MapRepositoryEndpoints();
app.MapSourceControlRulesEndpoints();

// Portable archive surface (SRS DATA-01..DATA-05).
app.MapArchiveEndpoints();

// Permission-scoped PostgreSQL full-text search surface (SRS SRH-001..SRH-003).
app.MapSearchEndpoints();
app.MapSpecificationEndpoints();

// Schema registry surface (SRS SCH-001..SCH-003, KNW-008).
app.MapSchemaEndpoints();

// Relationship and relation-type registry surface (SRS REL-001..REL-005, REL-007, SCH-007, BR-007).
app.MapRelationshipEndpoints();

// Provenance and activities surface (SRS PRO-001..PRO-005, PRO-008, REV-006, REV-007, REV-008).
app.MapActivityEndpoints();

// Artifact and evidence surface (SRS ART-001..ART-004, ART-006, ART-008, PRO-006).
app.MapArtifactEndpoints();
app.MapEvidenceEndpoints();

// Agent principal, capability grant and context-package surface (SRS AGT-001..AGT-005, AGT-010, AGT-013).
app.MapAgentEndpoints();

// Commercial Pilot surface (SRS COM-001..COM-026).
app.MapCommercialEndpoints();
app.MapPlatformEndpoints();

// Requirement impact analysis and plan rebase decisions (dynamic project state §6–§8).
app.MapImpactEndpoints();

// Coordination plane REST surface (SRS MCO / MCP foundations).
app.MapCoordinationEndpoints();

// MCP Coordination Plane surface (SRS MCP-001).
app.MapMcpEndpoints();

// Credential-to-token exchange and verified-identity surface (SRS TEN-007).
app.MapAuthenticationEndpoints();
app.MapVersionEndpoints();

// Tenant registration provisions an Owner immediately. Email verification is not part of this step.
app.MapRegistrationEndpoints();

// Development pilot human JWT bootstrap (disabled when OIDC authority is configured or in Production).
if (PilotAuthEndpoints.IsPilotEnabled(app.Environment, app.Configuration))
{
    app.MapPilotAuthEndpoints();
}

app.Run();

// Exposes the generated entry point to WebApplicationFactory in the integration test project.
public partial class Program;
