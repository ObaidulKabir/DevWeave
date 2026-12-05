using DevWeave.Contracts.Activities.V1;
using DevWeave.Domain.Activities;
using DevWeave.Domain.Agents;
using DevWeave.Domain.Knowledge;

namespace DevWeave.Contracts.Agents.V1;

public sealed record RegisterAgentRequest(string Email);

/// <summary>Owner-assigned short name for an agent. Email remains the stable identity.</summary>
public sealed record AssignAgentAliasRequest(string Alias);

public sealed record IssueAgentCredentialRequest(string Label, DateTimeOffset? ExpiresAt);

public sealed record AuthenticateAgentRequest(Guid CredentialId, string Secret);

/// <summary>Credential-only exchange: the credential id is in the route, so only the secret is sent.</summary>
public sealed record ExchangeCredentialRequest(string Secret);

/// <summary>
/// Connects an agent to a project in one step. Give AgentId to reuse an agent, or NewAgentEmail to create one, never
/// both and never neither. Preset is Planning, Execution or Combined (one agent that does both).
/// </summary>
public sealed record ConnectAgentRequest(
    Guid? AgentId,
    string? NewAgentEmail,
    Guid ProjectId,
    string Preset,
    string? Label = null,
    DateTimeOffset? ExpiresAt = null,
    Classification ClassificationCeiling = Classification.Internal);

/// <summary>Owner-side check that an agent is set up to reach a project; needs no key secret.</summary>
public sealed record CheckAgentConnectionRequest(Guid ProjectId);

/// <summary>Owner-side key test; ProjectId enables the MCP initialize and grant checks.</summary>
public sealed record TestAgentCredentialRequest(string Secret, Guid? ProjectId);

public sealed record RevokeAgentCredentialRequest(Guid Actor);

public sealed record DisableAgentCredentialRequest(Guid Actor);

public sealed record EnableAgentCredentialRequest(Guid Actor);

public sealed record RotateAgentCredentialRequest(Guid Actor, DateTimeOffset? ExpiresAt);

public sealed record GrantAgentCapabilityRequest(
    Guid AgentId,
    Guid? ProjectId,
    AgentCapability Capability,
    DateTimeOffset? ExpiresAt,
    Classification ClassificationCeiling = Classification.Internal);

public sealed record ApproveAgentGrantRequest(Guid Approver);

public sealed record RevokeAgentGrantRequest(Guid Revoker);

public sealed record AssembleContextPackageRequest(
    string TaskKey,
    string IdempotencyKey,
    IReadOnlyList<Guid> ItemIds);

public sealed record RecordAgentExecutionRequest(
    Guid AgentId,
    Guid ContextPackageId,
    string Purpose,
    ActivityStatus Status,
    DateTimeOffset StartedAt,
    DateTimeOffset? EndedAt,
    string Provider,
    string Model,
    string? ModelVersion = null,
    string? ConfigurationFingerprint = null,
    string? ToolFingerprint = null,
    string? ExternalRunReference = null,
    string? AuthorizationContext = null,
    IReadOnlyList<ActivityOutputRequest>? Outputs = null);