using System.Collections;
using System.Text.Json;
using DevWeave.Domain.Evidence;
using DevWeave.Application.Evidence;
using DevWeave.Application.Abstractions;
using DevWeave.Application.Abstractions.Planned;
using DevWeave.Application.Coordination;
using DevWeave.Application.Knowledge;
using DevWeave.Application.Lifecycle;
using DevWeave.Application.Planning;
using DevWeave.Application.SourceControl;
using DevWeave.Application.Relations;
using DevWeave.Application.Schema;
using DevWeave.Application.Specifications;
using DevWeave.Application.Versioning;
using DevWeave.Contracts.Planning.V1;
using DevWeave.Domain.Specifications;
using DevWeave.Contracts.Planned.V1;
using DevWeave.Domain.Coordination;
using DevWeave.Domain.Knowledge;
using DevWeave.Domain.Identity;
using DevWeave.Domain.Lifecycle;
using DevWeave.Domain.Projects;
using DevWeave.Domain.Relations;
using DevWeave.Domain.Schema;
using DevWeave.Domain.Schema.Templates;
using DevWeave.Domain.SourceControl;
using Microsoft.Extensions.Logging;

namespace DevWeave.Mcp.Protocol;

/// <summary>
/// Project-scoped MCP protocol adapter. Tools map to canonical coordination ports;
/// durable channel state remains authoritative (SRS §17, ARCH §10.2).
/// </summary>
public sealed class McpServer
{
    /// <summary>When and how to report, in the same words wherever an agent reads about it.</summary>
    public const string Reporting =
        "Report once, on what you took: report_work_item for a Work item you claimed, report_workthrough for a work package you leased. " +
        "When it is finished, say what you built, which acceptance criteria are met and which are not, and how you checked each. " +
        "Never say it is finished while a criterion is not met or a test fails. " +
        "As soon as you are stuck, report Blocked with the one thing you need and from whom: people see it at once, and silence helps nobody. " +
        "Plain words for a person, no source and no secrets.";

    /// <summary>How to use the specification catalog, in the same words wherever an agent reads about it.</summary>
    public const string CatalogFirst =
        "Use the built-in catalog first: read get_spec_catalog and next_open_topics. When a profile of a pack fits, " +
        "propose_spec_profile with it instead of deciding topic by topic. Otherwise propose one decision per open topic, " +
        "only from list_spec_options, and take the recommended option unless the rationale says why it does not fit. " +
        "Extend the catalog with propose_spec_overlay only when no topic or option fits, and say which ones you looked at. " +
        "Turning on a pack is an extension too. A person decides about each of them.";

    /// <summary>What a design agent writes before work is built (ADR-005), in the same words wherever it reads about it.</summary>
    public const string CriteriaFirst =
        "Write the acceptance criteria before the work: every piece of work you propose builds at least one requirement " +
        "that has testable acceptance criteria (in a functional requirement, acceptanceCriteria with an id such as AC-1 and " +
        "one observable statement). A person approves them before the work is built. Never rewrite an approved criterion to " +
        "fit what was built.";

    /// <summary>When and how to record proof (ADR-005), in the same words wherever an agent reads about it.</summary>
    public const string ProofRule =
        "When a piece of work you took is built, record proof with record_test_result for each acceptance criterion of the " +
        "requirements it builds: what you checked and what happened in plain words for a person, what you did not check, and " +
        "the test counts. Record a failure as a failure. A person accepts it; you cannot.";

    private readonly RecordTestResult _recordTestResult;
    private readonly ICoordinationChannels _channels;
    private readonly IRuntimeRegistry _runtimeRegistry;
    private readonly ILeaseAuthority _leases;
    private readonly IPlanBaselines _baselines;
    private readonly IParticipationScheduler _scheduler;
    private readonly ICodebaseRegistry _codebases;
    private readonly IIntegrationQueue _integration;
    private readonly IWorkStatusReader _status;
    private readonly PlanDesignService _planning;
    private readonly KnowledgeQuestionService _knowledgeQuestions;
    private readonly PlanImportService _planImport;
    private readonly ImplementationBundles _bundles;
    private readonly PullRequestReader _pullRequests;
    private readonly SourceControlRules _sourceControlRules;
    private readonly ListWorkItems _listWorkItems;
    private readonly TransitionWorkItem _transitionWorkItem;
    private readonly ClaimNextReadyWorkItem _claimNextReadyWorkItem;
    private readonly WorkClaimPolicy _claimPolicy;
    private readonly SpecificationService _specs;
    private readonly IAgentGrantRepository _grants;
    private readonly ICoordinationRepository _coordination;
    private readonly ISchemaDefinitionRepository _schemas;
    private readonly IKnowledgeTypeDefinitionRepository _knowledgeTypes;
    private readonly IRelationTypeRepository _relationTypes;
    private readonly IProjectReporting _reporting;
    private readonly ILogger<McpServer> _logger;
    private readonly JsonSerializerOptions _options;

    public const string ProtocolVersion = "2026-07-28";

    public McpServer(
        ICoordinationChannels channels,
        IRuntimeRegistry runtimeRegistry,
        ILeaseAuthority leases,
        IPlanBaselines baselines,
        IParticipationScheduler scheduler,
        ICodebaseRegistry codebases,
        IIntegrationQueue integration,
        IWorkStatusReader status,
        PlanDesignService planning,
        KnowledgeQuestionService knowledgeQuestions,
        PlanImportService planImport,
        ImplementationBundles bundles,
        PullRequestReader pullRequests,
        SourceControlRules sourceControlRules,
        ListWorkItems listWorkItems,
        TransitionWorkItem transitionWorkItem,
        ClaimNextReadyWorkItem claimNextReadyWorkItem,
        WorkClaimPolicy claimPolicy,
        RecordTestResult recordTestResult,
        SpecificationService specs,
        IAgentGrantRepository grants,
        ICoordinationRepository coordination,
        ISchemaDefinitionRepository schemas,
        IKnowledgeTypeDefinitionRepository knowledgeTypes,
        IRelationTypeRepository relationTypes,
        IProjectReporting reporting,
        ILogger<McpServer> logger)
    {
        _channels = channels;
        _runtimeRegistry = runtimeRegistry;
        _leases = leases;
        _baselines = baselines;
        _scheduler = scheduler;
        _codebases = codebases;
        _integration = integration;
        _status = status;
        _planning = planning;
        _knowledgeQuestions = knowledgeQuestions;
        _planImport = planImport;
        _bundles = bundles;
        _pullRequests = pullRequests;
        _sourceControlRules = sourceControlRules;
        _listWorkItems = listWorkItems;
        _transitionWorkItem = transitionWorkItem;
        _claimNextReadyWorkItem = claimNextReadyWorkItem;
        _claimPolicy = claimPolicy;
        _recordTestResult = recordTestResult;
        _specs = specs;
        _grants = grants;
        _coordination = coordination;
        _schemas = schemas;
        _knowledgeTypes = knowledgeTypes;
        _relationTypes = relationTypes;
        _reporting = reporting;
        _logger = logger;
        _options = new JsonSerializerOptions
        {
            PropertyNameCaseInsensitive = true,
            PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
            DefaultIgnoreCondition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull,
            // An agent reads this text as it is. Escaped, an apostrophe is \u0027 and every letter of a Bengali title six characters.
            Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        };
    }

    public async Task<JsonRpcResponse> HandleRequestAsync(
        AuthorizedScope scope,
        Guid runtimeId,
        JsonRpcRequest request,
        CancellationToken ct = default)
    {
        try
        {
            if (request.Method is McpMethods.CallTool or McpMethods.SendMessage or McpMethods.ReplayMessages)
            {
                await RefuseIfKilledAsync(scope, runtimeId, ct);
                await _runtimeRegistry.SeenAsync(scope, runtimeId, ct);
            }

            object? result = request.Method switch
            {
                McpMethods.Initialize => HandleInitialize(request),
                McpMethods.ListTools => await HandleListToolsAsync(scope, ct),
                McpMethods.CallTool => await HandleCallToolAsync(scope, runtimeId, request, ct),
                McpMethods.ListResources => McpCatalogue.ListResources(),
                McpMethods.ReadResource => McpCatalogue.ReadResource(RequireParam(request, "uri")),
                McpMethods.ListPrompts => McpCatalogue.ListPrompts(),
                McpMethods.GetPrompt => McpCatalogue.GetPrompt(RequireParam(request, "name"), PromptArguments(request)),
                McpMethods.SendMessage => await HandleSendMessageAsync(scope, runtimeId, request, ct),
                McpMethods.ReplayMessages => await HandleReplayAsync(scope, request, ct),
                _ => throw new InvalidOperationException($"Method not found: {request.Method}")
            };

            return new JsonRpcResponse("2.0", request.Id, result, null);
        }
        catch (Exception ex) when (DescribeError(ex) is { } known)
        {
            _logger.LogInformation("MCP request {Method} refused: {Kind}", request.Method, known.Data);
            return new JsonRpcResponse("2.0", request.Id, null, known);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error handling MCP request {Method}", request.Method);
            return new JsonRpcResponse("2.0", request.Id, null, new JsonRpcError(-32603, ex.Message, null));
        }
    }

    private async Task RefuseIfKilledAsync(AuthorizedScope scope, Guid runtimeId, CancellationToken ct)
    {
        if (runtimeId != Guid.Empty &&
            await _coordination.IsTargetKilledAsync(scope.TenantId, scope.ProjectId, KillSwitchTargetType.Runtime, runtimeId, ct))
            throw new ConflictException("This runtime has been stopped by a kill switch.");
        if (await _coordination.IsTargetKilledAsync(
                scope.TenantId, scope.ProjectId, KillSwitchTargetType.AgentPrincipal, scope.ActorId.Value, ct))
            throw new ConflictException(AgentStops.Stopped);
    }

    private static object HandleInitialize(JsonRpcRequest request)
    {
        var requested = ReadRequestedProtocolVersion(request.Params);
        if (requested is not null && !string.Equals(requested, ProtocolVersion, StringComparison.Ordinal))
            throw new ArgumentException(
                $"Unsupported protocol version '{requested}'. This server supports {ProtocolVersion}.");

        return new
        {
        protocolVersion = ProtocolVersion,
        supportedProtocolVersions = new[] { ProtocolVersion },
        capabilities = new
        {
            tools = new { listChanged = false },
            resources = new { subscribe = false, listChanged = false },
            prompts = new { listChanged = false }
        },
        serverInfo = new
        {
            name = "DevWeave-Coordination-Plane",
            // The DevWeave build version (docs/version-policy.md); the protocol version above stays fixed.
            version = DevWeaveBuild.Version
        },
        // Agent-facing Foundation MVP constraints (TEN/GOV/ART/EXP). Keep tools/list descriptions aligned.
        instructions =
            $"DevWeave project MCP supports protocol version {ProtocolVersion} only. " +
            "initialize with another protocolVersion is refused; omitting it accepts the advertised version. " +
            "DevWeave project MCP is project-scoped and identity-bound: every request must carry a verified " +
            "tenant, project, principal, and runtime — never trust clientInfo for scope. " +
            "Knowledge and plan reads honor the caller's grant classification ceiling " +
            "(Owner/Admin humans reach Restricted; Member/Viewer humans and agents are capped by role or grant). " +
            "Confidential and Restricted objects are omitted, not errored, when above the ceiling. " +
            "Tool success acknowledges a durable control-plane commit only — not recipient delivery, human approval, " +
            "verification, or merge. Change sets are repository references only; never paste source code or secrets. " +
            "Export/import manifests include artifact checksums; mismatched checksums are rejected. " +
            "Production humans authenticate via OIDC; agents use issued credentials and active project grants. " +
            "An agent token works only while the key it was made with does: on HTTP 401 sign in again, and if that is refused too, stop and tell the Owner. " +
            "Use a Planning agent (ReadKnowledge/WriteKnowledge) for propose_initial_plan and design tools; " +
            "use an Execution agent (ExecuteWorkflow) for leases and change sets. " +
            "Platform support access to tenant data requires a time-bounded TEN-009 grant (no standing access). " +
            "Empty-project Knowledge, Relations, outline, and Work are published only through propose_initial_plan " +
            "plus Owner approval in Studio Plan import. send_project_message is a Coordination log and never " +
            "materializes those tabs. Procedure: (1) read_plan_outline — if empty, import here; " +
            "(2) list_schemas and copy typeId plus the schemaVersion marked isLatest, then get_template for each type you use — " +
            "if schemas is empty, stop and ask the Owner to register and publish schemas (agents cannot); " +
            "(3) list_relation_types when submitting relations — use an active code; sourceRef and targetRef must " +
            "be knowledge refs from this bundle, never file paths; " +
            "(4) propose_initial_plan with a unique idempotencyKey, requireEmptyProject true when the outline is " +
            "empty (false skips the empty check and still cannot add a second outline root), knowledge[], " +
            "outline[] with exactly one root (parentRef null), and optional codebaseTargets[] git identities " +
            "(provider, owner/name or remote URL, branch, commit SHA — never clones, blobs, diffs, or source); " +
            "(5) success returns status Proposed — ask the Owner to Approve and materialize. You cannot approve " +
            "your own proposal. Proposal status is only Proposed, Approved, or Rejected; there is no Done, and " +
            "work items in the bundle have no completion field. After approval, use propose_plan_expansion for incremental children and " +
            "register_codebase_target / list_codebase_targets for additional git pointers. Git hosting remains authoritative. " +
            CriteriaFirst + " " +
            "A Work item's status comes from list_work_items and is reported with report_work_item (reported/done) " +
            "or update_work_item_plan_state (Planned or Ready). Verifying, approving, cancelling and changing the plan stay with people in Studio. " +
            "You are one desktop agent (Cursor, Claude, or similar) among many, on any device, sharing one git " +
            "codebase. DevWeave is the control plane, not the IDE and not the git host. Pick one case: " +
            "C0 connect — register_runtime, list_codebase_targets, then get_plan_status or read_plan_outline; " +
            "C1 brainstorm and C3 empty plan — Planning only, propose_initial_plan, never send_project_message; " +
            "C3 existing build — the git repo already has the product: if read_plan_outline is empty, propose_initial_plan " +
            "with requireEmptyProject true and one work item per built, partial, or unstarted slice; do not send status Done. " +
            "A project has one outline root, so requireEmptyProject false does not attach another tree. " +
            "Change a requirement by a human revision; read_plan_outline keeps each work link on the previous revision until a human re-pins it. " +
            "There is no MCP tool to add a revision. propose_plan_expansion is refused until that new revision is human-reviewed, and it still only files a child proposal. " +
            "After the Owner approves, " +
            "list_work_items (new items are Planned / NotStarted / Unverified / Pending) and report_work_item done for a slice " +
            "already in git, InProgress for a partial slice, and leave NotStarted when work has not begun. " +
            "Send expectedVersion from that list; a stale version is -32009. Then get_project_metrics: " +
            "work.completion_estimate is reported-complete items divided by all work items, and work.reported_completed_count is the count. " +
            "closedloop.evidence_backed_completion stays 0 until a human verifies. Reported completion is not acceptance. " +
            "C2 specifications — propose_spec_* and wait until a human binds them. " + CatalogFirst + " " +
            "C4 later design — propose_plan_expansion, and propose_relations to connect or correct items that already exist; " +
            "C5 plan moved — a new plan version does not stop everything. If get_work_status says canProgress true, keep going on the same " +
            "package and lease; when planNote is set, check that what you build still fits. If it says canProgress false, read " +
            "continuationWorkPackageId. When it is set, the work goes on there and your lease moved along. When blockedReason says its design was " +
            "not read again, read get_implementation_bundle and then confirm_design_read. " +
            "When there is no continuation, stop coding, report_workthrough Blocked, and release_lease. " +
            "If approvedRevisionDrift or revisionDrift is present, a newer approved revision is waiting. " +
            "Keep implementing the locked revision. There is no MCP tool to add a revision, approve it, or lock a plan version. " +
            "Claimed work comes with its bundle: what to build, its tests, the parts, rules, contracts and data involved, and what is not " +
            "settled. Read its warnings first, build from it, and read it again with get_implementation_bundle instead of guessing. " +
            "When you report Completed, a person checks the work in Studio and either finishes it or sends it back with a reason. " +
            "Work that was sent back is ready again for any agent: the first warning and history say what was wrong, so put that right " +
            "instead of starting over. " +
            "Reporting: " + Reporting + " " +
            "If the bundle has a pullRequestRule, follow it: the project listens to GitHub, and the person sees the tests of a pull request " +
            "only if it names the work. The answer to your report says which tests failed there. " +
            "Projects can set rules for how agents use GitHub: read get_source_control_rules and follow what rules says. " +
            ProofRule + " " +
            "C6 code — one execution agent, one live lease, one disjoint resourceScope, commit in git, never paste source here, " +
            "and submit_change_set your commit while you still hold the lease; " +
            "C7 test and C8 quality — run locally, then report as under Reporting; you cannot verify or approve, " +
            "and neither can the person who built the work; " +
            "C9 handoff — submit_change_set if there is a new commit, release_lease, then send_project_message the SHA, paths, and remaining scope before another device continues; " +
            "C10 integrate — request_integration queues a reference, it does not merge; read what became of it in integrations of get_work_status. " +
            "If it is Rejected, outcome says why: put that right, take the lease again if it ended, submit a new change set and request again with a new idempotencyKey; " +
            "C11 production — there is no deploy tool; deploy only after a human has verified and approved in Studio or the API. " +
            "C12 refused — -32009 conflict, -32004 not-found, -32003 forbidden, -32602 invalid, -32601 unknown tool; do not retry a conflict. " +
            "A second device must register its own runtime and must not heartbeat a lease held elsewhere. " +
            "Design catalogue: Knowledge items and relations are the design, and they can describe a whole application: " +
            "vision, goals, personas and assumptions; terms, entities, business rules and domain events; requirements; flows, " +
            "state machines and screens; components, interfaces, data stores, external systems and where they run; roles; " +
            "test cases and risks; decisions and open questions. Record what only the owner can answer as an open question " +
            "instead of guessing. The prompt describe_application turns an idea into a complete first plan. Every canonical type has a template — call " +
            "get_template(typeId) or read the MCP resource devweave://templates/{typeId} (devweave://catalogue lists them) " +
            "before writing an item: it says what the type is for and not for, gives each field's help and an example, a " +
            "checklist, the relations it usually has, what makes it ready to decide and ready to build, and a worked example. " +
            "The prompts draft_knowledge_item and review_knowledge_item write or check one item from its template. " +
            "New items use the isLatest schemaVersion. An item keeps its type. A person can move it onto a newer active schema of that type; " +
            "until they do, revisions stay on the schema version the item is pinned to. " +
            "Content may carry optional facets when its schema has them: priority (must, should, could, won't), value (low, " +
            "medium, high), effort (XS to XL), confidence, owner, dueBy (YYYY-MM-DD) and tags; set priority on every requirement. " +
            "list_relation_types and devweave://relations give each code's phrase and inversePhrase (a component satisfies a requirement; the " +
            "requirement is satisfied by the component), its meaning and the types allowed at each end. Use the most specific " +
            "relation that is true: satisfies when a part of the design meets a requirement, implements only when a component " +
            "carries out an interface, specification or state machine, verifies for a test case, validates for what people said, " +
            "governs for what must be followed when building, references when nothing else fits. A refused relation names " +
            "the ones that would work. Some relations carry details, such as whether uses waits for the answer (mode sync or async) " +
            "or which acceptance criteria verifies covers: list_relation_types gives each relation's details, and a relation in a " +
            "plan or a proposal can send them with its rationale. After the first plan, list_relations reads the recorded relations " +
            "and propose_relations suggests new or corrected ones, which a person accepts or rejects. People review items in Studio " +
            "through a form labelled by the template, and may have the DevWeave assistant answer their questions about an " +
            "item; list_knowledge_questions marks those answeredByAssistant."
        };
    }

    private static string? ReadRequestedProtocolVersion(object? parameters)
    {
        if (parameters is null)
            return null;

        var element = parameters is JsonElement json
            ? json
            : JsonSerializer.SerializeToElement(parameters);
        if (element.ValueKind is JsonValueKind.Null or JsonValueKind.Undefined)
            return null;
        if (element.ValueKind != JsonValueKind.Object)
            throw new ArgumentException("initialize params must be an object.");
        if (!element.TryGetProperty("protocolVersion", out var version) || version.ValueKind == JsonValueKind.Null)
            return null;
        if (version.ValueKind != JsonValueKind.String)
            throw new ArgumentException("protocolVersion must be a string.");

        var text = version.GetString();
        return string.IsNullOrWhiteSpace(text) ? null : text.Trim();
    }

    private static JsonElement ParamsObject(JsonRpcRequest request)
    {
        if (request.Params is null)
            return default;
        var element = request.Params is JsonElement json ? json : JsonSerializer.SerializeToElement(request.Params);
        if (element.ValueKind is JsonValueKind.Null or JsonValueKind.Undefined)
            return default;
        if (element.ValueKind != JsonValueKind.Object)
            throw new ArgumentException($"{request.Method} params must be an object.");
        return element;
    }

    private static string RequireParam(JsonRpcRequest request, string name)
    {
        var parameters = ParamsObject(request);
        if (parameters.ValueKind != JsonValueKind.Object ||
            !parameters.TryGetProperty(name, out var value) || value.ValueKind != JsonValueKind.String ||
            string.IsNullOrWhiteSpace(value.GetString()))
            throw new ArgumentException($"{request.Method} requires {name}.");
        return value.GetString()!.Trim();
    }

    /// <summary>A prompt's arguments: MCP sends them as strings; other scalars are read as their text.</summary>
    private static IReadOnlyDictionary<string, string> PromptArguments(JsonRpcRequest request)
    {
        var parameters = ParamsObject(request);
        var result = new Dictionary<string, string>(StringComparer.Ordinal);
        if (parameters.ValueKind != JsonValueKind.Object ||
            !parameters.TryGetProperty("arguments", out var arguments) || arguments.ValueKind != JsonValueKind.Object)
            return result;
        foreach (var argument in arguments.EnumerateObject())
            result[argument.Name] = argument.Value.ValueKind == JsonValueKind.String
                ? argument.Value.GetString()!
                : argument.Value.GetRawText();
        return result;
    }

    private async Task<object> HandleListToolsAsync(AuthorizedScope scope, CancellationToken ct)
    {
        var capabilities = scope.ProjectId is null
            ? new HashSet<Domain.Agents.AgentCapability>()
            : await McpToolAuthorization.LoadActiveCapabilitiesAsync(
                _grants, scope.TenantId, scope.ProjectId, scope.ActorId, ct);

        var tools = AllTools()
            .Where(tool => McpToolAuthorization.IsAllowed(tool.Name, capabilities))
            .Select(tool => tool.Descriptor)
            .ToArray();
        return new { tools };
    }

    private static (string Name, object Descriptor)[] AllTools() =>
    [
        NamedTool("send_project_message", "Send a durable coordination log to a channel. Does not create Knowledge, Relations, Work, or a Plan import proposal. Empty-project design must use propose_initial_plan on a Planning agent instead.",
            new { channelId = UuidProp(), messageType = StringProp(), payload = new { type = "object" }, idempotencyKey = StringProp() },
            new[] { "channelId", "messageType", "payload", "idempotencyKey" }),
        NamedTool("read_messages_after_cursor", "Replay durable channel messages after a sequence cursor",
            new { channelId = UuidProp(), afterSequence = new { type = "integer" }, limit = new { type = "integer" } },
            new[] { "channelId" }),
        NamedTool("list_messages", "Alias of read_messages_after_cursor: list durable messages on a channel after a sequence cursor",
            new { channelId = UuidProp(), afterSequence = new { type = "integer" }, limit = new { type = "integer" } },
            new[] { "channelId" }),
        NamedTool("acknowledge_messages", "Record acknowledgement through a sequence. Does not record read or acceptance.",
            new { channelId = UuidProp(), processedThroughSequence = new { type = "integer" } },
            new[] { "channelId", "processedThroughSequence" }),
        NamedTool("notify_messages", "Record that a notification was dispatched through a sequence. Does not record read, acknowledgement, or acceptance.",
            new { channelId = UuidProp(), processedThroughSequence = new { type = "integer" } },
            new[] { "channelId", "processedThroughSequence" }),
        NamedTool("accept_messages", "Record recipient acceptance through a sequence. Does not record notification, read, or acknowledgement.",
            new { channelId = UuidProp(), processedThroughSequence = new { type = "integer" } },
            new[] { "channelId", "processedThroughSequence" }),
        NamedTool("get_message_delivery", "Read persistence, notification, read, acknowledgement, and acceptance for one sequence. A saved message stays unread and unaccepted until those cursors move.",
            new { channelId = UuidProp(), through = new { type = "integer" } },
            new[] { "channelId", "through" }),
        NamedTool("open_channel", "Open a project coordination channel",
            new { channelType = StringProp(), campaignId = UuidProp(), workPackageId = UuidProp() },
            new[] { "channelType" }),
        NamedTool("list_channels", "List coordination channels in this project so execution clients can discover channel ids",
            new { }, Array.Empty<string>()),
        NamedTool("register_runtime", "Register this agent runtime instance for the project. executionLocation is CustomerManaged or DevWeaveManaged. capabilities, provider, location, workspaceProvider, and billingMeter are stored on the runtime. They are not campaign fields, and registration does not provision a runner.",
            new
            {
                runtimeClass = StringProp(), protocolVersion = StringProp(),
                capabilities = new { type = "array", items = new { type = "string" } },
                attestationRef = StringProp(),
                executionLocation = StringProp("CustomerManaged or DevWeaveManaged. Defaults to CustomerManaged."),
                provider = StringProp("Runtime or model provider. Defaults to customer."),
                workspaceProvider = StringProp(),
                billingMeter = StringProp(),
            },
            new[] { "runtimeClass", "protocolVersion", "attestationRef" }),
        NamedTool("heartbeat_lease", "Renew a lease you hold, before it runs out. One renewal is for 8 hours at most, and the answer says until when; renew as often as you need while you work. A lease that ran out cannot be renewed: take the work again with request_assignment",
            new { leaseId = UuidProp(), expectedFence = new { type = "integer" }, expiresAt = StringProp() },
            new[] { "leaseId", "expectedFence", "expiresAt" }),
        NamedTool("request_assignment", "Acquire an exclusive lease for one disjoint resourceScope. One desktop agent and one device hold it. Nobody else can hold a part that overlaps it, in any campaign of the same repository: a conflict says who holds what until when, so choose files outside it or wait. Do not code before this succeeds. Write resourceScope as files and folders from the root of the repository, separated by commas, for example src/Shop, tests/Shop; wildcards are fine, descriptions are refused. Ask for what you will touch and no more. It is yours for 8 hours at most; expiresAt in the answer says until when, and heartbeat_lease renews it. The answer names the branch of the lease, and in rules what the project asks of you on GitHub, if anything",
            new { workPackageId = UuidProp(), resourceScope = StringProp(), expiresAt = StringProp(), idempotencyKey = StringProp() },
            new[] { "workPackageId", "resourceScope", "expiresAt", "idempotencyKey" }),
        NamedTool("get_plan_status", "The plan version that applies now (currentVersion, for example 1.2), every campaign, and approvedRevisionDrift when a newer approved revision is not in the lock yet. Call at start-up and whenever a request is refused. A drift entry is not permission to implement the new revision",
            new { }, Array.Empty<string>()),
        NamedTool("list_work_packages", "List a campaign's work packages with status, declared scope and whether each can still progress (and why not)",
            new { campaignId = UuidProp() }, new[] { "campaignId" }),
        NamedTool("get_work_status", "Check whether one work package can still progress. When canProgress is false, blockedReason says why and what to do. continuationWorkPackageId is the package on which this one goes on, with your lease. planNote, when there is one, names something the work depends on that changed: check that what you build still fits. revisionDrift lists a newer approved revision that execution does not follow until a person locks. integrations lists the newest integrations asked for with this package's change sets: status, and in outcome the note of the last step, for a Rejected one the reason. Accepted means it still fits the plan, not that it is merged. findings lists what DevWeave noticed about pushes for this package: put right what is Flagged",
            new { workPackageId = UuidProp() }, new[] { "workPackageId" }),
        NamedTool("create_work_package", "Create a work package under a campaign's plan version. Declare what it implements (approved knowledge revisions from that version, work items, specification topics) so plan changes can be traced to it",
            new
            {
                campaignId = UuidProp(), baselineId = UuidProp(), objective = StringProp(),
                implementsRevisionIds = new { type = "array", items = UuidProp() },
                workItemIds = new { type = "array", items = UuidProp() },
                specTopics = new { type = "array", items = StringProp() },
            },
            new[] { "campaignId", "baselineId", "objective" }),
        NamedTool("release_lease", "Release a lease you hold. Always allowed, including after the plan changed. Record your commits with submit_change_set first: without a lease you cannot",
            new { leaseId = UuidProp(), expectedFence = new { type = "integer" } },
            new[] { "leaseId", "expectedFence" }),
        NamedTool("submit_change_set", "Record a commit for an open work package while you hold a lease on it, as repository references only (providerRef, commit SHA, paths) — never source code or secrets. If your lease ended, take it again with request_assignment first. Subject to content policy",
            new
            {
                workPackageId = UuidProp(),
                codebaseTargetId = new { type = "string", format = "uuid", description = "From list_codebase_targets: a pointer to a repository the campaign is pinned to." },
                providerRef = StringProp("Where the change is, for example github:pr/42."),
                commitSha = StringProp("The id of the commit: 7-64 character hex SHA. Not a branch or tag name."),
                changedPaths = new { type = "array", items = StringProp("The name of one changed file, on one line. Never its content.") },
            },
            new[] { "workPackageId", "codebaseTargetId", "providerRef", "commitSha" }),
        NamedTool("report_workthrough", "Report on a work package you leased. " + Reporting + " kind is Succeeded, with outcome (what you built, in a sentence) and whatSucceeded (which acceptance criteria are met and how you checked each), or Blocked, with outcome and blockedReason (the one thing you need, and from whom). Optional steps and changeSetId. Allowed even when canProgress is false. It is your word, not verification, approval, merge, or deploy",
            new
            {
                workPackageId = UuidProp(),
                kind = StringProp(),
                outcome = StringProp(),
                whatSucceeded = StringProp(),
                blockedReason = StringProp(),
                changeSetId = UuidProp(),
                steps = new { type = "array", items = StringProp() },
            },
            new[] { "workPackageId", "kind", "outcome" }),
        NamedTool("confirm_design_read", "Use this when get_work_status says that the design of a work package was not read again since the plan changed. First read it with get_implementation_bundle for each work item, compare it with what you already built, and then say in note, in your own words, what the change means for this work: what stays, what you change. Plain words, no source. The work can go on after that. The note is kept in the history, where people read it",
            new { workPackageId = UuidProp(), note = StringProp() }, new[] { "workPackageId", "note" }),
        NamedTool("request_integration", "Queue a change set for integration. Only an agent that held a lease on its work package can ask. The decision re-checks the plan; work the plan has moved past is rejected, not merged. A person can also reject it and say why. Read the result in integrations of get_work_status. The same idempotencyKey returns the same queue item, also after it was decided. Ref-only change sets; no source payloads",
            new { changeSetId = UuidProp(), idempotencyKey = StringProp() },
            new[] { "changeSetId", "idempotencyKey" }),
        NamedTool("list_ready_work", "Deprecated alias of create_work_package: despite its name it creates a package. Use create_work_package",
            new
            {
                campaignId = UuidProp(), baselineId = UuidProp(), objective = StringProp(),
                implementsRevisionIds = new { type = "array", items = UuidProp() },
                workItemIds = new { type = "array", items = UuidProp() },
                specTopics = new { type = "array", items = StringProp() },
            },
            new[] { "campaignId", "baselineId", "objective" }),
        NamedTool("get_plan_baseline", "Describe a locked plan baseline as an export-style manifest (stable revision ids). Artifact checksum integrity is enforced on tenant export/import paths; do not invent checksums",
            new { baselineId = UuidProp() },
            new[] { "baselineId" }),
        NamedTool("read_plan_outline", "Read the published project outline, revision-pinned Work links, and your own proposals within your ReadKnowledge grant and classification ceiling. Items above the ceiling are omitted (not errored). A newer requirement revision does not move a work link; the link stays on the previous revision until a human re-pins it. If the outline is empty, submit design with propose_initial_plan — do not post it on Coordination.",
            new { }, Array.Empty<string>()),
        NamedTool("propose_plan_expansion", "Submit a child Knowledge idea under an already published parent for human review on Plan outline. The call also creates the matching Knowledge item as an unreviewed draft (same key, title and typeId, with content seeded from your rationale where the type's schema allows), so a person can review it straight away on the Knowledge page and then accept the proposal against it; the response's draft says where it is and what is missing. Nothing is approved, and the parent is not revised. The typeId must be an active schema from list_schemas (read its template with get_template first, and write the rationale so a person can fill the template's required fields from it); the draft uses the type's newest active schema version. The key must not already belong to an item with a different title or type. Refused while the parent's current revision is not human-reviewed. Use propose_initial_plan instead when the project outline is empty. " + CriteriaFirst + " " +
            "Requires WriteKnowledge grant within your classification ceiling",
            new { parentItemId = UuidProp(), key = StringProp(), title = StringProp(), typeId = StringProp(), rationale = StringProp() },
            new[] { "parentItemId", "key", "title", "typeId", "rationale" }),
        NamedTool("propose_work_item", "Propose one unit of claimable work against a published, human-reviewed outline item, for a person to create from the Work page. Nothing becomes work or claimable until they accept it; accepting creates the work item, pins it to the revision you wrote against and wires its dependencies in one step. Use read_plan_outline for the outline items and list_work_items for existing work. dependsOn lists work item ids this one must wait for; the control plane also adds the work already linked to items your item depends on (depends_on relations), and the response shows which dependencies you named and which were inferred. Size the work so one agent can finish and check it in a sitting (1-4 hours), with acceptance checks in the description. Refused if the item is not reviewed, the work key already exists or is already proposed, or a dependency is unknown. If the requirement is revised before a person decides, the proposal can only be rejected and you propose again. Requires WriteKnowledge grant within your classification ceiling",
            new { knowledgeItemId = UuidProp(), key = StringProp(), title = StringProp(), description = StringProp(), dependsOn = new { type = "array", items = UuidProp() } },
            new[] { "knowledgeItemId", "key", "title", "description" }),
        NamedTool("list_relations", "Read the relations recorded between this project's Knowledge items, each with its id, the sentence it stands for (reads: Order service uses Payments API), its rationale and its details. Pass itemId to get one item's relations, read from both ends, or relationTypeCode to get one kind. yourProposals lists the relations you proposed with their status and, once decided, the reviewer's decisionNote. Use it before propose_relations, so you do not propose what is already there and can correct what is wrong. At most 300 relations are returned; truncated says there are more, so narrow the request. Relations to items above your classification ceiling are omitted. Requires ReadKnowledge",
            new { itemId = UuidProp(), relationTypeCode = StringProp("Only this relation, by its code from list_relation_types.") },
            Array.Empty<string>()),
        NamedTool("get_implementation_bundle", "Read everything the design says about building something, in one answer: the linked design item at the revision a person approved, then sections in the order you need them. openPoints is what is not settled; checks the tests; requirements what it has to do; parts the components and screens involved; rules the business rules, constraints, quality requirements and decisions to follow; contracts the interfaces and other systems; data the entities and where they are stored; behaviour the flows, states and events; access the roles; operation where it runs; terms words with a fixed meaning; purpose why it exists. technology lists the binding technology choices (resolve_spec explains one). Each item says how it is connected, with the relation's details, and whether that revision is approved. history says what happened to a work item before: who started, finished, checked or sent it back, and what they wrote. types says what each kind of design item is. Read warnings first: they say when a person sent the work back and why, when the design has moved on, when something conflicts or has been replaced, and which open question you must not answer yourself. Pass workItemId or key for a work item (claim_next_ready_work_item already returned it; read it again after a pause or when you take over work), or knowledgeItemId for any design item. Content is limited to about 40000 characters; leftOut names what did not fit, and each can be read by its id. Items above your classification ceiling are omitted. Requires ReadKnowledge",
            new
            {
                workItemId = UuidProp(),
                key = StringProp("Work item key, instead of workItemId."),
                knowledgeItemId = UuidProp(),
            },
            Array.Empty<string>()),
        NamedTool("propose_relations", "Propose relations between Knowledge items that already exist, for a person to accept or reject one by one on the Relations page. Nothing in the design changes until they do. Use it after the first plan: to connect an item added later, to record a relation you found while working, or to correct one. All relations in a call are filed, or none: a refusal names the one that is wrong (relations[2]) and, when its ends do not fit, the relations that would work. rationale says why it is true, in words the reviewer can check; it stays on the relation. details are the relation's own fields from list_relation_types, such as {\"mode\": \"async\", \"protocol\": \"HTTPS\"} for uses; leave out what you do not know. To change an existing relation, its kind, direction, rationale or details, send its id from list_relations as replacesRelationshipId; it must connect the same two items, and it ends when a person accepts yours. Refused when the relation is already recorded or already waiting for a decision. Requires WriteKnowledge within your classification ceiling",
            new
            {
                relations = ArrayOf(
                    ObjectSchema(
                        new
                        {
                            sourceItemId = UuidProp(),
                            targetItemId = UuidProp(),
                            relationTypeCode = StringProp("Active code from list_relation_types. It reads from source to target."),
                            rationale = StringProp("Why this is true, at most 2000 characters."),
                            details = new { type = "object", description = "Optional. The relation's own fields, as list_relation_types lists them in details." },
                            replacesRelationshipId = new { type = "string", format = "uuid", description = "Optional. The relation this one corrects, from list_relations." },
                        },
                        ["sourceItemId", "targetItemId", "relationTypeCode", "rationale"]),
                    "Between 1 and 50 relations."),
            },
            new[] { "relations" }),
        NamedTool("list_knowledge_questions", "List the questions reviewers have asked about Knowledge items in this project, so you can answer them before they approve. Each question names the item (key, title, type), the revision the reviewer was reading (with its content, so you need not look it up), the field they asked about if any, and whether the item has moved on since (currentRevisionNumber is newer than askedRevisionNumber). Defaults to open questions; pass status Answered or Withdrawn, or knowledgeItemId to narrow. A reviewer can ask the DevWeave assistant to answer instead of waiting for you: that closes the question and it is listed as Answered with answeredByAssistant true, so read Answered questions to see what was said about your design and correct it through the reviewer if it is wrong. Items above your classification ceiling are omitted. Requires ReadKnowledge or WriteKnowledge",
            new { knowledgeItemId = UuidProp(), status = StringProp("Open (default), Answered or Withdrawn.") },
            Array.Empty<string>()),
        NamedTool("answer_knowledge_question", "Answer a reviewer's open question about a Knowledge item, in plain text a person can act on: say what the item means, why you chose it, and what you would change if the reviewer disagrees. Answering never changes the item or approves anything; if the design should change, say what and let the reviewer decide (they can reject with a reason, or you can raise a plan expansion proposal). An answered question cannot be answered again, including one the DevWeave assistant already answered. Requires WriteKnowledge",
            new { questionId = UuidProp(), answer = StringProp("The answer, up to 4000 characters.") },
            new[] { "questionId", "answer" }),
        NamedTool("propose_initial_plan",
            CriteriaFirst + " " +
            "Publish a Knowledge/outline/Relations/Work bundle for Owner approval. This is the only MCP path that can populate those Studio tabs. send_project_message never creates plan records. " +
            "Procedure: call read_plan_outline (empty tree => import here, including an existing git product DevWeave has not recorded); call list_schemas and copy typeId/schemaVersion (if schemas is empty, stop — the Owner must publish schemas); call list_relation_types for relationTypeCode if you include relations (endpoints must be knowledge refs, not file paths); call this tool; then tell the Owner to open Studio → Plan import → Approve and materialize. An empty outline can still hide an existing knowledge key; that key is refused. Success returns id with status Proposed. You cannot approve your own proposal. Proposal status is Proposed, Approved, or Rejected — there is no Done. Default requireEmptyProject is true. A project has one outline root, so false does not add another tree or edit an existing requirement. A changed requirement is a new human revision; this tool has no revision field, and work links stay on the previous revision. Work items have no status field; they materialize as Planned / NotStarted. After approval, record how much of an existing build is finished with report_work_item (done, InProgress, or NotStarted) and read work.completion_estimate from get_project_metrics. That estimate is not verification. " +
            "Break the requirements down properly before you propose, because agents will later take the work with claim_next_ready_work_item in dependency order: one work item per piece an agent can finish and check in a sitting (aim for 1-4 hours, never above the 8-hour claim limit); a description that says what is delivered and how it is verified; dependsOnRefs wherever one item truly needs another finished first, and none where it does not, so independent items can run in parallel; a workLink from every work item to the requirement it delivers; and work for every requirement. The response includes a breakdown (items ready at the start, longest chain, critical path, requirement coverage) with advisory warnings: fix what you can and propose again under a new idempotencyKey. " +
            "Write each item from its type's template (get_template, or the prompt draft_knowledge_item): use the isLatest schemaVersion, fill the required fields, set facets.priority on requirements, meet the template's checklist, and add the relations it usually has where the other item is in the bundle. Each knowledge item needs ref, key, title, typeId, schemaVersion, classification (Public|Internal|Confidential|Restricted within your ceiling), representationKind (Text|StructuredData|Diagram|Chart|Document|Media|ExternalReference; never SourceCode), content, and reason. Outline needs exactly one root with parentRef null; every itemRef is a knowledge ref. Work priority is Low|Normal|High|Critical. workLinks.knowledgeRef must be in the outline. Optional codebaseTargets[] record git-host identity only (provider, repositoryId, targetBranch, baseCommitSha). Requires WriteKnowledge on a Planning agent.",
            new
            {
                idempotencyKey = StringProp("Stable client key. Repeating the same key with the same bundle returns the existing proposal."),
                requireEmptyProject = new
                {
                    type = "boolean",
                    description = "Default true, including an existing git product whose DevWeave outline is still empty. Refuse when outline nodes already exist. An existing knowledge key is still a conflict when the outline is empty. False skips the outline check and still cannot add a second outline root or change an existing requirement.",
                },
                knowledge = ArrayOf(
                    ObjectSchema(
                        new
                        {
                            @ref = StringProp("Client-local id unique in this bundle (max 100 characters). Referenced by outline, relations, and workLinks."),
                            key = StringProp("Stable knowledge key unique in the project."),
                            title = StringProp(),
                            typeId = StringProp("Must match list_schemas.typeId (schema namespace). Do not invent values."),
                            schemaVersion = StringProp("Must match list_schemas.schemaVersion. Use the version marked isLatest."),
                            classification = StringProp("Public, Internal, Confidential, or Restricted. Must not exceed the agent grant ceiling."),
                            representationKind = StringProp("Text, StructuredData, Diagram, Chart, Document, Media, or ExternalReference. SourceCode is refused."),
                            content = StringProp("Item body as a JSON-encoded string that conforms to the type's schema (get_template.contentSchema, or list_schemas.contentSchema for a type without a template; see exampleContent), for example \"{\\\"statement\\\":\\\"...\\\"}\". May include an optional facets object (priority, value, effort, confidence, owner, dueBy, tags) when the schema has one. Plain prose is rejected. Not source code or secrets. Max 100000 characters."),
                            reason = StringProp("Why this item belongs in the initial plan."),
                            description = StringProp("Optional longer summary."),
                        },
                        ["ref", "key", "title", "typeId", "schemaVersion", "classification", "representationKind", "content", "reason"]),
                    "At least one knowledge draft; at most 100."),
                outline = ArrayOf(
                    ObjectSchema(
                        new
                        {
                            itemRef = StringProp("Knowledge ref from this bundle."),
                            parentRef = StringProp("Knowledge ref of the parent, or omit/null for the single root."),
                            position = new { type = "integer", description = "Nonnegative sibling order." },
                        },
                        ["itemRef", "position"]),
                    "Connected tree with exactly one root (parentRef null). At most 100 nodes."),
                relations = ArrayOf(
                    ObjectSchema(
                        new
                        {
                            sourceRef = StringProp("Knowledge ref from this bundle, not a file path."),
                            targetRef = StringProp("Knowledge ref from this bundle, not a file path."),
                            relationTypeCode = StringProp("Active code from list_relation_types."),
                            rationale = StringProp("Optional. Why this is true, when the two items do not make it obvious."),
                            details = new { type = "object", description = "Optional. The relation's own fields, as list_relation_types lists them in details." },
                        },
                        ["sourceRef", "targetRef", "relationTypeCode"]),
                    "Optional. At most 200. Both endpoints must be knowledge refs."),
                milestones = ArrayOf(
                    ObjectSchema(
                        new
                        {
                            @ref = StringProp("Client-local milestone id unique in this bundle."),
                            key = StringProp(),
                            title = StringProp(),
                            dueAt = StringProp("Optional ISO-8601 due date."),
                        },
                        ["ref", "key", "title"]),
                    "Optional. At most 50."),
                workItems = ArrayOf(
                    ObjectSchema(
                        new
                        {
                            @ref = StringProp("Client-local work id unique in this bundle."),
                            key = StringProp(),
                            title = StringProp(),
                            description = StringProp(),
                            milestoneRef = StringProp("Optional milestone ref from this bundle."),
                            priority = StringProp("Low, Normal, High, or Critical."),
                            dependsOnRefs = new { type = "array", items = StringProp("Other work item refs in this bundle. Must be acyclic.") },
                        },
                        ["ref", "key", "title", "description", "priority"]),
                    "Optional. At most 200. No status or Done field: completion is reported after Owner approval with report_work_item."),
                workLinks = ArrayOf(
                    ObjectSchema(
                        new
                        {
                            workItemRef = StringProp("Work item ref from this bundle."),
                            knowledgeRef = StringProp("Knowledge ref that also appears in outline."),
                        },
                        ["workItemRef", "knowledgeRef"]),
                    "Optional links from work items to outline knowledge."),
                codebaseTargets = ArrayOf(
                    ObjectSchema(
                        new
                        {
                            @ref = StringProp("Client-local id unique in this bundle."),
                            provider = StringProp("Git host, for example github."),
                            repositoryId = StringProp("owner/name or a clean remote URL. No credentials, local paths, clones, or file contents."),
                            targetBranch = StringProp("Protected or default branch name."),
                            baseCommitSha = StringProp("7-40 character hex SHA currently observed."),
                            reason = StringProp("Optional note for the Owner."),
                        },
                        ["ref", "provider", "repositoryId", "targetBranch", "baseCommitSha"]),
                    "Optional git-host pointers. At most 10. Never source."),
            },
            ["idempotencyKey", "knowledge", "outline"]),
        NamedTool("list_codebase_targets", "List registered git repository pointers for this project (provider, repositoryId, branch, SHA, canonical ref, browse URL). isPrimary marks the one to start from when a repository has several. Pointers an Owner or Admin retired are left out. References only — DevWeave never stores clones or source. Planning and execution agents may call this.",
            new { }, Array.Empty<string>()),
        NamedTool("get_source_control_rules", "Read what this project's people ask of agents on GitHub: every control with its mode (Off, Watch or Enforce), and in rules what that means for you, one sentence each. No rules means nothing beyond the agent guide is asked. Read it before you register a repository. Only people change the rules",
            new { }, Array.Empty<string>()),
        NamedTool("register_codebase_target", "Record a git repository identity as a references-only codebase target. Accepts owner/name or a clean GitHub remote URL, plus branch and commit SHA. Never send clones, blobs, diffs, or source. Does not start a campaign. Idempotent for the same provider/repo/branch/SHA. The first pointer of a repository is its primary one; later ones wait until an Owner or Admin chooses them. A pointer they retired is refused: do not register it again. If the project accepts agents' pointers itself, the answer has state Proposed and a note: it waits for an Owner or Admin. Requires WriteKnowledge.",
            new
            {
                provider = StringProp("Git host, for example github."),
                repositoryId = StringProp("owner/name or https://github.com/owner/name.git — no credentials."),
                targetBranch = StringProp(),
                baseCommitSha = StringProp("7-40 character hex SHA."),
            },
            ["provider", "repositoryId", "targetBranch", "baseCommitSha"]),
        NamedTool("list_schemas", "List active published Knowledge schemas plus catalogue metadata (name, category, useFor, isCanonical, storageKind). Each type may have several active versions: create new items with the schema marked isLatest, and call get_template for that type's fields, guidance, checklist and a worked example. An item keeps the version it was created with. Prefer canonical typeIds such as requirements.functional / requirements.nonfunctional for new plans; legacy plan.* schemas remain valid. Call before propose_initial_plan and copy typeId (namespace) and schemaVersion. Each schema carries exampleContent (a valid starting document). A type with a template names it in template: call get_template for its JSON Schema and guidance. A type without one carries contentSchema here. Knowledge content is the JSON-encoded string of an object that conforms to that schema, not free text. Aggregate-mapped catalogue concepts (planning.work-item, execution.activity-report, verification.result) are not Knowledge schemas.",
            new { }, Array.Empty<string>()),
        NamedTool("get_template", "Read the template for a Knowledge type: what it is for and not for, each field with a label, help, example and whether it is required, the shared facets (priority, value, effort, confidence, owner, dueBy, tags), a quality checklist, the relations it usually has, what makes it ready to decide and ready to build, a complete worked example, and the JSON Schema for new items. Use it to choose the right type and to write an item a person can approve without asking what you meant.",
            new { typeId = StringProp() }, new[] { "typeId" }),
        NamedTool("list_relation_types", "List active relation types. Call before propose_initial_plan if you include relations, and before propose_relations. Use code as relationTypeCode. Each type gives phrase (how it reads from the source: a component satisfies a requirement) and inversePhrase (from the target: the requirement is satisfied by the component), a meaning, and allowedSourceTypeIds / allowedTargetTypeIds (empty means any type; withinFamily means both types share the part before the dot); a relation whose endpoints break those rules is refused, and the refusal names the relations that would work. Use the most specific one: verifies for a test, satisfies for a design that meets a requirement, references only when nothing else fits. details lists the fields a relation of that type can carry, each with its name, help, input, example and choices; all are optional, and any other field is refused. A template's typicalRelations (get_template) say which relations a type usually has. In a plan bundle, sourceRef and targetRef must be knowledge refs from the same bundle, not file paths.",
            new { }, Array.Empty<string>()),
        NamedTool("get_project_metrics", "Read authorized project metrics, including closed-loop verification, traceability, and evidence-backed completion. Each dimension is separate. For an existing build, work.completion_estimate is reported-complete work items divided by all work items, and work.reported_completed_count is that numerator. closedloop.evidence_backed_completion counts only items a human has verified. Reported completion is an estimate and is not verification. Read-only. Requires ReadKnowledge.",
            new { }, Array.Empty<string>()),
        NamedTool("list_work_items", "List this project's Work items with independent planned, reported, verification, and approval states. Use after Owner Plan import. A newly imported item is Planned / NotStarted / Unverified / Pending even when the git slice already exists; reportedState becomes Completed only after report_work_item done. ReadKnowledge. Verify and approve are not MCP tools — humans do those in Studio, one or two people depending on the project's settings. An item that goes from Completed back to NotStarted was sent back by a person; get_implementation_bundle says why. If the project is connected to GitHub, pullRequests says which pull requests name the item, whether they are merged, and which of their tests failed.",
            new { }, Array.Empty<string>()),
        NamedTool("report_work_item", "Report on a Work item you claimed. " + Reporting + " Put that in reason. state: InProgress, Blocked, Completed, Failed or NotStarted; done means Completed, not-done reopens it. Legal jumps: NotStarted to InProgress, Blocked, Completed or Failed; InProgress and Blocked to each other, Completed or Failed; Completed and Failed to InProgress only. Pass workItemId or key. Optional expectedVersion, the version from list_work_items. With ExecuteWorkflow you report the work you hold (claim_next_ready_work_item); with WriteKnowledge also other work, for example once for each slice of an existing build that was imported. It is your word and does not verify or approve the work: a person does that in Studio",
            new
            {
                workItemId = UuidProp(),
                key = StringProp("Work item key from list_work_items or plan import."),
                state = StringProp("ReportedExecutionState or done / not-done."),
                reason = StringProp("Completed: what you built, which acceptance criteria are met, and how you checked each. Blocked: the one thing you need, and from whom. No source or secrets."),
                expectedVersion = new { type = "integer", description = "CAS version from list_work_items. Defaults to the current version. A mismatch is -32009 conflict." },
            },
            ["state", "reason"]),
        NamedTool("update_work_item_plan_state", "Say whether planned work is ready to start: Planned or Ready. Pass workItemId or key. An agent cannot cancel planned work, bring it back or take it off the list: that is -32003. Say why it should happen in a message or in report_work_item, and an Owner or Admin decides. For how far the work is, use report_work_item. Optional expectedVersion. Requires WriteKnowledge.",
            new
            {
                workItemId = UuidProp(),
                key = StringProp("Work item key from list_work_items or plan import."),
                state = StringProp("Planned or Ready."),
                reason = StringProp("Why the planned state is changing."),
                expectedVersion = new { type = "integer", description = "CAS version from list_work_items. Defaults to the current version. A mismatch is -32009 conflict." },
            },
            ["state", "reason"]),
        NamedTool("claim_next_ready_work_item", "Ask the control plane for the next Work item you can start, and claim it exclusively in one call. Ready means Planned or Ready, NotStarted, and every dependency already reported Completed; the highest priority is taken first. You must report an estimate: estimateMinMinutes (the fewest minutes you expect) and estimateMaxMinutes (the most). The upper bound is your deadline: the control plane judges the claim against it, shows other agents and owners the window, and escalates if you overrun it. Optional filters: milestoneId or milestoneKey, and minPriority (Low, Normal, High, Critical = this priority or higher). Returns the claimed item (now reported InProgress by you) with what it depends on and what it unblocks, and bundle: everything the design says about building it (see get_implementation_bundle). Read bundle.warnings before you start: work that was sent back or left unfinished says so there, with the reason. If another agent takes the same item first you are handed the next one, so you never need to retry or see a conflict. If nothing is ready you get claimed=false with a reason and counts. A claim does not last forever: keep it alive with heartbeat_work_item while you work, give it up with release_work_item if you cannot finish, and report it Completed when done. Escalation follows your deadline: a short way past it the claim is Overdue (a warning), then another agent that asks for work takes it over and the response says reclaimed=true, and work far past its deadline or taken over twice is listed in needsAttention for a person and is not handed out. To keep working past your upper bound, send a new estimate with heartbeat_work_item before it passes. Requires ExecuteWorkflow or WriteKnowledge. Verify and approve stay with humans in Studio.",
            new
            {
                estimateMinMinutes = new { type = "integer", minimum = 0, description = "Your lower bound: the fewest minutes you expect the work to take." },
                estimateMaxMinutes = new { type = "integer", minimum = 1, description = "Your upper bound: the most minutes you expect it to take. This is your deadline; stay under it or send a new estimate." },
                milestoneId = UuidProp(),
                milestoneKey = StringProp("Only claim work in the milestone with this key."),
                minPriority = StringProp("Only claim work at this priority or higher: Low, Normal, High, or Critical."),
            },
            new[] { "estimateMinMinutes", "estimateMaxMinutes" }),
        NamedTool("heartbeat_work_item", "Tell the control plane you are still working on a Work item you claimed, with a short progress note. Your claim is judged against the upper bound you promised: once you are past it by the grace period another agent takes the work over, so send a new estimate (remainingMaxMinutes) before that if you need longer. A note alone records progress but does not move the deadline. Pass workItemId or key. Only the agent holding the claim can send it; if the claim was taken over you get a conflict and should stop. Requires ExecuteWorkflow or WriteKnowledge.",
            new
            {
                workItemId = UuidProp(),
                key = StringProp("Work item key."),
                note = StringProp("What you have done so far."),
                remainingMinMinutes = new { type = "integer", minimum = 0, description = "Optional new lower bound: the fewest minutes still needed from now." },
                remainingMaxMinutes = new { type = "integer", minimum = 1, description = "Optional new upper bound: the most minutes still needed from now. Sending it moves your deadline; leave it out to keep the deadline you promised." },
                expectedVersion = new { type = "integer", description = "Optional CAS version. Defaults to the current version." },
            },
            ["note"]),
        NamedTool("record_test_result", ProofRule + " The criterion is one of the requirements the work is linked to: criterionItemId from get_implementation_bundle, criterionKey such as AC-1. Never send source, logs with secrets or file contents.",
            new
            {
                workItemId = UuidProp(), key = StringProp("Work item key, instead of workItemId"), criterionItemId = UuidProp(), criterionKey = StringProp("Such as AC-1"),
                succeeded = new { type = "boolean" }, @checked = StringProp("What you checked, in plain words"), happened = StringProp("What happened, in plain words"),
                notChecked = StringProp("What you did not check, or 'nothing'"), passed = IntProp(), failed = IntProp(), skipped = IntProp(),
                commitSha = StringProp("The full 40-character commit SHA, so GitHub's own result can be shown beside yours"), runUrl = StringProp("https address of the run, if there is one"),
            },
            new[] { "criterionItemId", "criterionKey", "succeeded", "checked", "happened", "notChecked", "passed", "failed" }),
        NamedTool("release_work_item", "Give a claimed Work item back so any agent can take it, when you cannot or will not finish it. Pass workItemId or key and a reason. The item returns to NotStarted and appears as ready work again. Only the agent holding the claim can release it. Requires ExecuteWorkflow or WriteKnowledge.",
            new
            {
                workItemId = UuidProp(),
                key = StringProp("Work item key."),
                reason = StringProp("Why you are giving it up."),
                expectedVersion = new { type = "integer", description = "Optional CAS version. Defaults to the current version." },
            },
            ["reason"]),
        NamedTool("resolve_spec", "Resolve the single binding specification decision for a topic in this project, as data. Returns origin, revision ids and any conflicts. Honors ReadKnowledge grant",
            new { topic = StringProp() }, new[] { "topic" }),
        NamedTool("get_effective_spec", "Read every binding specification decision for this project, plus undecided topics and incompatibilities. Honors ReadKnowledge grant",
            new { }, Array.Empty<string>()),
        NamedTool("list_spec_topics", "List this project's specification topics (built-in packs plus approved custom ones) with legal choices and typed parameters",
            new { }, Array.Empty<string>()),
        NamedTool("get_spec_catalog", "Read the effective specification catalog: packs, topics, profiles and any overlay problems. Look here before proposing anything. Honors ReadKnowledge grant",
            new { }, Array.Empty<string>()),
        NamedTool("list_spec_options", "List ranked options for a topic, marking which are recommended and which are compatible with decisions that already bind. Choose from this list",
            new { topic = StringProp() }, new[] { "topic" }),
        NamedTool("next_open_topics", "List topics that still need a decision, in the order they should be decided",
            new { }, Array.Empty<string>()),
        NamedTool("get_spec_pack_upgrades", "List available upgrades for built-in packs this project is held back on, with a diff and affected decisions",
            new { }, Array.Empty<string>()),
        NamedTool("propose_spec_profile", "Propose a whole profile (or a custom list of decisions) as one bundle for a single human approval. Prefer a profile of the built-in catalog that fits. Each decision is validated against its topic. Requires WriteKnowledge grant",
            new { profile = StringProp(), level = StringProp(), decisions = new { type = "array", items = new { type = "object" } }, rationale = StringProp() },
            new[] { "level" }),
        NamedTool("propose_spec_overlay", "Propose a catalog extension (custom topics, options, profiles, hidden or deprecated options, or turning on a pack). Only when nothing in the built-in catalog fits: say what you looked at. Needs human approval before it applies. Requires WriteKnowledge grant",
            new { overlay = new { type = "object" }, rationale = StringProp() }, new[] { "overlay" }),
        NamedTool("propose_spec_decision", "Propose a specification decision for a topic that has no binding decision. It is validated against the topic definition and needs human approval before it binds. Requires WriteKnowledge grant",
            new { topic = StringProp(), level = StringProp(), choice = StringProp(), @params = new { type = "object" }, rationale = StringProp() },
            new[] { "topic", "level", "choice" }),
    ];

    private async Task<object> HandleCallToolAsync(
        AuthorizedScope scope,
        Guid runtimeId,
        JsonRpcRequest request,
        CancellationToken ct)
    {
        using var doc = JsonDocument.Parse(request.Params?.ToString() ?? "{}");
        var root = doc.RootElement;
        if (!root.TryGetProperty("name", out var nameEl) || nameEl.GetString() is not { Length: > 0 } name)
            throw new ArgumentException("tools/call requires name.");
        var args = root.TryGetProperty("arguments", out var rawArgs) ? rawArgs : default;

        // Arguments are always a JSON object (or absent). Anything else is a client bug and is refused
        // with a clear message instead of being guessed at.
        if (args.ValueKind is not (JsonValueKind.Object or JsonValueKind.Undefined or JsonValueKind.Null))
            throw new ArgumentException(
                "tools/call 'arguments' must be a JSON object, for example {\"workPackageId\": \"...\"}. " +
                "Arrays and other shapes are not accepted.");

        if (scope.ProjectId is null)
            throw new UnauthorizedTenantException("MCP tools require a project scope.");
        await McpToolAuthorization.EnsureCanCallAsync(
            _grants, scope.TenantId, scope.ProjectId, scope.ActorId, name, ct);

        object payload = name switch
        {
            "send_project_message" or "send_message" => await SendFromArgsAsync(scope, runtimeId, args, ct),
            "read_messages_after_cursor" or "list_messages" => await ReplayFromArgsAsync(scope, args, ct),
            "acknowledge_messages" => await AckFromArgsAsync(scope, args, ct),
            "notify_messages" => await NotifyFromArgsAsync(scope, args, ct),
            "accept_messages" => await AcceptFromArgsAsync(scope, args, ct),
            "get_message_delivery" => await DeliveryFromArgsAsync(scope, args, ct),
            "open_channel" => await OpenChannelFromArgsAsync(scope, args, ct),
            "list_channels" => await ListChannelsAsync(scope, ct),
            "register_runtime" => await RegisterRuntimeFromArgsAsync(scope, args, ct),
            "heartbeat_lease" => await RenewLeaseFromArgsAsync(scope, runtimeId, args, ct),
            "request_assignment" => await AcquireLeaseFromArgsAsync(scope, runtimeId, args, ct),
            "list_ready_work" or "create_work_package" => await CreatePackageFromArgsAsync(scope, args, ct),
            "get_plan_status" => await _status.GetPlanStatusAsync(scope, ct),
            "list_work_packages" => new
            {
                workPackages = await _status.ListWorkPackagesAsync(
                    scope, args.GetProperty("campaignId").GetGuid(), ct),
            },
            "get_work_status" => await _status.GetWorkStatusAsync(scope, args.GetProperty("workPackageId").GetGuid(), ct),
            "release_lease" => await ReleaseLeaseFromArgsAsync(scope, runtimeId, args, ct),
            "submit_change_set" => await SubmitChangeSetFromArgsAsync(scope, args, ct),
            "report_workthrough" => await ReportWorkthroughFromArgsAsync(scope, args, ct),
            "confirm_design_read" => await _status.ConfirmDesignReadAsync(
                scope, args.GetProperty("workPackageId").GetGuid(), args.GetProperty("note").GetString() ?? string.Empty, ct),
            "request_integration" => new
            {
                queueItemId = await _integration.EnqueueAsync(scope, args.GetProperty("changeSetId").GetGuid(),
                    args.GetProperty("idempotencyKey").GetString()!, ct),
            },
            "get_plan_baseline" => await DescribeBaselineFromArgsAsync(scope, args, ct),
            "read_plan_outline" => PlanDesignProjection.Outline(
                await _planning.ReadAsync(scope.TenantId, scope.ProjectId!, scope.ActorId, ct)),
            "propose_plan_expansion" => PlanDesignProjection.ProposalWithDraft(
                await _planning.ProposeWithDraftAsync(scope.TenantId, scope.ProjectId!,
                scope.ActorId, new KnowledgeItemId(args.GetProperty("parentItemId").GetGuid()),
                args.GetProperty("key").GetString()!, args.GetProperty("title").GetString()!,
                args.GetProperty("typeId").GetString()!, args.GetProperty("rationale").GetString()!, ct)),
            "propose_work_item" => PlanDesignProjection.WorkProposed(
                await _planning.ProposeWorkAsync(scope.TenantId, scope.ProjectId!, scope.ActorId,
                    new KnowledgeItemId(args.GetProperty("knowledgeItemId").GetGuid()),
                    args.GetProperty("key").GetString()!, args.GetProperty("title").GetString()!,
                    args.GetProperty("description").GetString()!,
                    args.TryGetProperty("dependsOn", out var dependsOn) && dependsOn.ValueKind == JsonValueKind.Array
                        ? dependsOn.EnumerateArray().Select(id => new WorkItemId(id.GetGuid())).ToArray()
                        : [], ct)),
            "list_relations" => await ListRelationsFromArgsAsync(scope, args, ct),
            "get_implementation_bundle" => await GetBundleFromArgsAsync(scope, args, ct),
            "propose_relations" => PlanDesignProjection.RelationsProposed(
                await _planning.ProposeRelationsAsync(scope.TenantId, scope.ProjectId!, scope.ActorId, RelationDrafts(args), ct)),
            "list_knowledge_questions" => await ListKnowledgeQuestionsFromArgsAsync(scope, args, ct),
            "answer_knowledge_question" => await AnswerKnowledgeQuestionFromArgsAsync(scope, args, ct),
            "propose_initial_plan" => await ProposeInitialPlanFromArgsAsync(scope, args, ct),
            "list_codebase_targets" => await ListCodebaseTargetsFromArgsAsync(scope, ct),
            "get_source_control_rules" => await DescribeSourceControlRulesAsync(scope, ct),
            "register_codebase_target" => await RegisterCodebaseFromArgsAsync(scope, args, ct),
            "list_schemas" => await ListSchemasAsync(ct),
            "get_template" => KnowledgeTemplateView.Project(KnowledgeTemplateView.Require(RequireString(args, "typeId"))),
            "list_relation_types" => await ListRelationTypesAsync(ct),
            "list_work_items" => await ListWorkItemsFromArgsAsync(scope, ct),
            "get_project_metrics" => new
            {
                metrics = await _reporting.GetMetricsAsync(scope, DateTimeOffset.UtcNow, ct),
            },
            "report_work_item" => await ReportWorkItemFromArgsAsync(scope, args, ct),
            "update_work_item_plan_state" => await UpdateWorkItemPlanStateFromArgsAsync(scope, args, ct),
            "claim_next_ready_work_item" => await ClaimNextReadyWorkItemFromArgsAsync(scope, args, ct),
            "heartbeat_work_item" => await HeartbeatWorkItemFromArgsAsync(scope, args, ct),
            "release_work_item" => await ReleaseWorkItemFromArgsAsync(scope, args, ct),
            "record_test_result" => await RecordTestResultFromArgsAsync(scope, args, ct),
            "resolve_spec" => SpecProjection.Resolution(await _specs.ResolveAsync(
                scope.TenantId, scope.ProjectId!, scope.ActorId, args.GetProperty("topic").GetString()!, ct)),
            "get_effective_spec" => SpecProjection.Effective(await _specs.EffectiveAsync(
                scope.TenantId, scope.ProjectId!, scope.ActorId, ct)),
            "list_spec_topics" => new
            {
                topics = (await _specs.CatalogAsync(scope.TenantId, scope.ProjectId!, scope.ActorId, ct))
                    .Topics.Select(SpecProjection.Topic).ToArray(),
            },
            "get_spec_catalog" => SpecProjection.Catalog(await _specs.CatalogAsync(
                scope.TenantId, scope.ProjectId!, scope.ActorId, ct)),
            "list_spec_options" => SpecProjection.Options(await _specs.OptionsAsync(
                scope.TenantId, scope.ProjectId!, scope.ActorId, args.GetProperty("topic").GetString()!, ct)),
            "next_open_topics" => new
            {
                topics = SpecProjection.OpenTopics(await _specs.OpenTopicsAsync(
                    scope.TenantId, scope.ProjectId!, scope.ActorId, ct)),
            },
            "propose_spec_overlay" => await ProposeOverlayFromArgsAsync(scope, args, ct),
            "propose_spec_profile" => await ProposeBundleFromArgsAsync(scope, args, ct),
            "get_spec_pack_upgrades" => new
            {
                upgrades = SpecProjection.Upgrades(await _specs.UpgradesAsync(
                    scope.TenantId, scope.ProjectId!, scope.ActorId, ct)),
            },
            "propose_spec_decision" => await ProposeSpecFromArgsAsync(scope, args, ct),
            _ => throw new InvalidOperationException($"Unknown tool: {name}")
        };
        return ToCallToolResult(payload);
    }

    private async Task<object> ListChannelsAsync(AuthorizedScope scope, CancellationToken ct)
    {
        var channels = await _coordination.ListChannelsByProjectAsync(scope.TenantId, scope.ProjectId!, ct);
        return new
        {
            channels = channels
                .OrderByDescending(channel => channel.CreatedAt)
                .Select(channel => new
                {
                    id = channel.Id.Value,
                    type = channel.ChannelType,
                    campaignId = channel.CampaignId?.Value,
                    workPackageId = channel.WorkPackageId?.Value,
                    channelType = channel.ChannelType,
                    visibility = channel.Visibility,
                    sequenceHighWatermark = channel.SequenceHighWatermark,
                    createdAt = channel.CreatedAt,
                })
                .ToArray(),
        };
    }

    private async Task<object> ListSchemasAsync(CancellationToken ct)
    {
        var schemas = await _schemas.ListAsync(ct);
        var types = (await _knowledgeTypes.ListAsync(ct))
            .ToDictionary(type => type.TypeId, StringComparer.Ordinal);
        var active = schemas.Where(schema => schema.IsActive).ToArray();
        var versionsByType = active
            .GroupBy(schema => schema.Namespace, StringComparer.Ordinal)
            .ToDictionary(group => group.Key, group => group.Select(schema => schema.Version).ToArray(), StringComparer.Ordinal);
        string? Latest(string typeId) => versionsByType.TryGetValue(typeId, out var versions)
            ? versions.First(version => KnowledgeTemplateView.IsLatest(version, versions))
            : null;
        return new
        {
            schemas = active
                .OrderBy(schema => schema.Namespace, StringComparer.Ordinal)
                .ThenBy(schema => schema.Version, Comparer<string>.Create(CanonicalKnowledgeCatalogue.CompareVersions))
                .Select(schema =>
                {
                    types.TryGetValue(schema.Namespace, out var type);
                    var template = KnowledgeTemplateView.For(schema);
                    return new
                    {
                        id = schema.Id.Value,
                        typeId = schema.Namespace,
                        schemaVersion = schema.Version,
                        isLatest = KnowledgeTemplateView.IsLatest(schema.Version, versionsByType[schema.Namespace]),
                        schema.Description,
                        isCanonical = type?.IsCanonical ?? false,
                        storageKind = type?.StorageKind.ToString() ?? KnowledgeStorageKind.KnowledgeEnvelope.ToString(),
                        // A templated type's schema is long and get_template returns it, so only the others carry theirs here.
                        template = template is null ? null : McpCatalogue.TemplateUriPrefix + template.TypeId,
                        contentSchema = template is null ? SchemaExampleBuilder.ParseSchema(schema.Document) : null,
                        exampleContent = template is not null && template.Version == schema.Version
                            ? template.Example
                            : SchemaExampleBuilder.BuildExampleContent(schema.Document),
                    };
                })
                .ToArray(),
            knowledgeTypes = types.Values
                .OrderByDescending(type => type.IsCanonical)
                .ThenBy(type => type.TypeId, StringComparer.Ordinal)
                .Select(type =>
                {
                    var template = KnowledgeTemplates.Find(type.TypeId);
                    return new
                    {
                        typeId = type.TypeId,
                        name = template?.Name,
                        category = template?.Category,
                        useFor = template?.UseFor,
                        type.Description,
                        latestSchemaVersion = Latest(type.TypeId),
                        hasTemplate = template is not null,
                        storageKind = type.StorageKind.ToString(),
                        type.IsCanonical,
                        defaultClassification = type.DefaultClassification.ToString(),
                    };
                })
                .ToArray(),
        };
    }

    private async Task<object> ListRelationsFromArgsAsync(AuthorizedScope scope, JsonElement args, CancellationToken ct)
    {
        var code = OptionalString(args, "relationTypeCode");
        return PlanDesignProjection.Relations(await _planning.ListRelationsAsync(scope.TenantId, scope.ProjectId!, scope.ActorId,
            OptionalGuid(args, "itemId") is { } id ? new KnowledgeItemId(id) : null, string.IsNullOrWhiteSpace(code) ? null : code.Trim(), ct));
    }

    private static RelationshipDraft[] RelationDrafts(JsonElement args)
    {
        if (args.ValueKind != JsonValueKind.Object || !args.TryGetProperty("relations", out var relations) || relations.ValueKind != JsonValueKind.Array)
            throw new ArgumentException("relations is required: a list of { sourceItemId, targetItemId, relationTypeCode, rationale }.");
        return relations.EnumerateArray().Select((relation, index) =>
        {
            if (relation.ValueKind != JsonValueKind.Object)
                throw new ArgumentException($"relations[{index}] must be an object.");
            Guid Id(string name) => OptionalGuid(relation, name) ?? throw new ArgumentException($"relations[{index}]: {name} is required.");
            return new RelationshipDraft(
                new KnowledgeItemId(Id("sourceItemId")),
                new KnowledgeItemId(Id("targetItemId")),
                OptionalString(relation, "relationTypeCode") ?? throw new ArgumentException($"relations[{index}]: relationTypeCode is required."),
                OptionalString(relation, "rationale"),
                relation.TryGetProperty("details", out var details) && details.ValueKind != JsonValueKind.Null ? details.GetRawText() : null,
                OptionalGuid(relation, "replacesRelationshipId") is { } replaces ? new RelationshipId(replaces) : null);
        }).ToArray();
    }

    private async Task<object> ListRelationTypesAsync(CancellationToken ct)
    {
        var types = await _relationTypes.ListActiveAsync(ct);
        return new
        {
            // Relations kept only for existing designs are left out, so an agent does not start using them.
            relationTypes = types
                .Select(type => (Type: type, Definition: RelationCatalogue.Find(type.Code)))
                .Where(entry => entry.Definition is not { Offered: false })
                .OrderBy(entry => entry.Type.Code, StringComparer.Ordinal)
                .Select(entry => new
                {
                    id = entry.Type.Id.Value,
                    entry.Type.Code,
                    entry.Type.Name,
                    phrase = RelationPhrases.Phrase(entry.Type.Code),
                    inversePhrase = RelationPhrases.Inverse(entry.Type.Code),
                    meaning = entry.Definition?.Meaning,
                    group = entry.Definition?.Group,
                    allowedSourceTypeIds = entry.Type.AllowedSourceTypeIds,
                    allowedTargetTypeIds = entry.Type.AllowedTargetTypeIds,
                    withinFamily = entry.Type.WithinFamily,
                    direction = entry.Type.Direction.ToString(),
                    cardinality = entry.Type.Cardinality.ToString(),
                    details = RelationDetails.FieldsOf(entry.Type.Code).Select(KnowledgeTemplateView.Field).ToArray(),
                })
                .ToArray(),
        };
    }

    private async Task<object> ProposeInitialPlanFromArgsAsync(AuthorizedScope scope, JsonElement args, CancellationToken ct)
    {
        var payload = JsonSerializer.Deserialize<InitialPlanProposalV1>(args.GetRawText(), _options)
            ?? throw new ArgumentException("propose_initial_plan arguments must be a plan bundle object.");
        payload = payload with
        {
            RequireEmptyProject = args.TryGetProperty("requireEmptyProject", out _)
                ? payload.RequireEmptyProject
                : true,
            Knowledge = payload.Knowledge ?? Array.Empty<PlanImportKnowledgeDraftV1>(),
            Outline = payload.Outline ?? Array.Empty<PlanImportOutlineDraftV1>(),
            Relations = payload.Relations ?? Array.Empty<PlanImportRelationDraftV1>(),
            Milestones = payload.Milestones ?? Array.Empty<PlanImportMilestoneDraftV1>(),
            WorkItems = payload.WorkItems ?? Array.Empty<PlanImportWorkItemDraftV1>(),
            WorkLinks = payload.WorkLinks ?? Array.Empty<PlanImportWorkLinkDraftV1>(),
            CodebaseTargets = payload.CodebaseTargets ?? Array.Empty<PlanImportCodebaseTargetDraftV1>(),
        };
        var proposal = await _planImport.ProposeAsync(scope.TenantId, scope.ProjectId!, scope.ActorId, payload, ct);
        var breakdown = PlanBreakdownAnalyzer.Analyze(payload);
        return new
        {
            id = proposal.Id.Value,
            proposal.IdempotencyKey,
            proposal.PayloadHash,
            status = proposal.Status.ToString(),
            proposal.RequireEmptyProject,
            proposedAt = proposal.ProposedAt,
            breakdown,
            advice = breakdown.Warnings.Count == 0
                ? "The breakdown looks sound. Ask the Owner to review it in Studio under Plan review."
                : "The breakdown has warnings. If you can improve the plan, propose it again under a new idempotencyKey and ask the Owner to reject this one; otherwise the Owner reviews it as it is.",
        };
    }

    private async Task<object> ListCodebaseTargetsFromArgsAsync(AuthorizedScope scope, CancellationToken ct)
    {
        var targets = await _codebases.ListAsync(scope, ct);
        return new { codebaseTargets = targets };
    }

    private async Task<object> RegisterCodebaseFromArgsAsync(AuthorizedScope scope, JsonElement args, CancellationToken ct)
    {
        var id = await _codebases.RegisterAsync(
            scope,
            args.GetProperty("provider").GetString()!,
            args.GetProperty("repositoryId").GetString()!,
            args.GetProperty("targetBranch").GetString()!,
            args.GetProperty("baseCommitSha").GetString()!,
            ct);
        var target = (await _codebases.ListWithRetiredAsync(scope, ct)).First(t => t.Id == id);
        return new
        {
            target.Id,
            target.Provider,
            target.RepositoryId,
            target.TargetBranch,
            target.BaseCommitSha,
            target.CanonicalRef,
            target.BrowseUrl,
            target.CreatedAt,
            target.State,
            target.IsPrimary,
            note = target.State == nameof(CodebaseTargetState.Proposed)
                ? "It waits until an Owner or Admin accepts it on Source control. No campaign can start from it before that. Do not register it again: ask them to look."
                : null,
        };
    }

    private async Task<object> DescribeSourceControlRulesAsync(AuthorizedScope scope, CancellationToken ct)
    {
        var policy = await _sourceControlRules.CurrentAsync(scope.TenantId, scope.ProjectId!, ct);
        return new
        {
            version = policy?.Version ?? 0,
            changedAt = policy?.ChangedAt,
            rules = AgentControls.ForAgents(policy),
            controls = AgentControls.All.Select(info => new
            {
                control = info.Control.ToString(),
                name = info.Name,
                mode = (policy?.ModeOf(info.Control) ?? ControlMode.Off).ToString(),
            }),
        };
    }

    private async Task<object> ProposeBundleFromArgsAsync(AuthorizedScope scope, JsonElement args, CancellationToken ct)
    {
        if (!Enum.TryParse<SpecScopeLevel>(args.GetProperty("level").GetString(), ignoreCase: true, out var level))
            throw new ArgumentException("level must be tenant or project.");

        var profile = args.TryGetProperty("profile", out var p) && p.ValueKind == JsonValueKind.String ? p.GetString() : null;
        var lines = args.TryGetProperty("decisions", out var d) && d.ValueKind == JsonValueKind.Array
            ? SpecCatalogJson.ReadDecisions(args)
            : null;
        var item = await _specs.ProposeBundleAsync(
            scope.TenantId, scope.ProjectId!, scope.ActorId, profile, level, lines,
            args.TryGetProperty("rationale", out var r) && r.ValueKind == JsonValueKind.String ? r.GetString()! : "Proposed by agent.", ct);
        return new { itemId = item.Id.Value, item.Key, state = item.State.ToString() };
    }

    private async Task<object> ProposeOverlayFromArgsAsync(AuthorizedScope scope, JsonElement args, CancellationToken ct)
    {
        var item = await _specs.ProposeOverlayAsync(
            scope.TenantId, scope.ProjectId!, scope.ActorId, args.GetProperty("overlay").GetRawText(),
            args.TryGetProperty("rationale", out var r) && r.ValueKind == JsonValueKind.String ? r.GetString()! : "Proposed by agent.", ct);
        return new { itemId = item.Id.Value, item.Key, state = item.State.ToString() };
    }

    private async Task<object> ProposeSpecFromArgsAsync(AuthorizedScope scope, JsonElement args, CancellationToken ct)
    {
        var topic = args.GetProperty("topic").GetString()!;
        var levelText = args.GetProperty("level").GetString();
        if (!Enum.TryParse<SpecScopeLevel>(levelText, ignoreCase: true, out var level))
            throw new ArgumentException("level must be tenant or project.");

        var decision = new Dictionary<string, object?>
        {
            ["topic"] = topic,
            ["scope"] = new { level = SpecDecisionJson.ToLevelString(level) },
            ["decision"] = new
            {
                choice = args.GetProperty("choice").GetString(),
                @params = args.TryGetProperty("params", out var p) ? JsonSerializer.Deserialize<JsonElement>(p.GetRawText()) : default(JsonElement?),
            },
        };
        if (args.TryGetProperty("rationale", out var rationale) && rationale.ValueKind == JsonValueKind.String)
            decision["rationale"] = rationale.GetString();

        var item = await _specs.ProposeAsync(
            scope.TenantId, scope.ProjectId!, scope.ActorId, topic, level,
            JsonSerializer.Serialize(decision), "Proposed by agent.", ct);
        return new { itemId = item.Id.Value, item.Key, state = item.State.ToString() };
    }

    private async Task<object> HandleSendMessageAsync(
        AuthorizedScope scope, Guid runtimeId, JsonRpcRequest request, CancellationToken ct)
    {
        var draft = JsonSerializer.Deserialize<MessageDraft>(request.Params?.ToString() ?? "{}", _options)
            ?? throw new ArgumentException("Invalid message draft.");
        return await _channels.SendAsync(scope, runtimeId, draft, ct);
    }

    private async Task<object> HandleReplayAsync(AuthorizedScope scope, JsonRpcRequest request, CancellationToken ct)
    {
        using var doc = JsonDocument.Parse(request.Params?.ToString() ?? "{}");
        var channelId = doc.RootElement.GetProperty("channelId").GetGuid();
        var after = doc.RootElement.TryGetProperty("afterSequence", out var afterEl) ? afterEl.GetInt64() : 0L;
        var limit = doc.RootElement.TryGetProperty("limit", out var limitEl) ? limitEl.GetInt32() : 50;
        return MessagePage(await _channels.ReplayAsync(scope, channelId, after, limit, ct));
    }

    private async Task<object> SendFromArgsAsync(AuthorizedScope scope, Guid runtimeId, JsonElement args, CancellationToken ct)
    {
        var draft = new MessageDraft(
            args.GetProperty("channelId").GetGuid(),
            args.GetProperty("messageType").GetString()!,
            "1.0",
            args.TryGetProperty("payload", out var payload) ? payload.GetRawText() : "{}",
            Array.Empty<ResourceRef>(),
            null,
            args.GetProperty("idempotencyKey").GetString()!);
        return await _channels.SendAsync(scope, runtimeId, draft, ct);
    }

    private async Task<object> ReplayFromArgsAsync(AuthorizedScope scope, JsonElement args, CancellationToken ct)
    {
        var channelId = args.GetProperty("channelId").GetGuid();
        var after = args.TryGetProperty("afterSequence", out var afterEl) ? afterEl.GetInt64() : 0L;
        var limit = args.TryGetProperty("limit", out var limitEl) ? limitEl.GetInt32() : 50;
        return MessagePage(await _channels.ReplayAsync(scope, channelId, after, Math.Clamp(limit, 1, 200), ct));
    }

    private static object MessagePage(Page<MessageView> page) => new
    {
        messages = page.Items,
        items = page.Items,
        nextCursor = page.NextCursor,
    };

    private async Task<object> AckFromArgsAsync(AuthorizedScope scope, JsonElement args, CancellationToken ct)
    {
        await _channels.AcknowledgeAsync(
            scope,
            args.GetProperty("channelId").GetGuid(),
            args.GetProperty("processedThroughSequence").GetInt64(),
            ct);
        return new { acknowledged = true };
    }

    private async Task<object> NotifyFromArgsAsync(AuthorizedScope scope, JsonElement args, CancellationToken ct)
    {
        await _channels.NotifyAsync(
            scope,
            args.GetProperty("channelId").GetGuid(),
            args.GetProperty("processedThroughSequence").GetInt64(),
            ct);
        return new { notified = true };
    }

    private async Task<object> AcceptFromArgsAsync(AuthorizedScope scope, JsonElement args, CancellationToken ct)
    {
        await _channels.AcceptAsync(
            scope,
            args.GetProperty("channelId").GetGuid(),
            args.GetProperty("processedThroughSequence").GetInt64(),
            ct);
        return new { accepted = true };
    }

    private async Task<object> DeliveryFromArgsAsync(AuthorizedScope scope, JsonElement args, CancellationToken ct)
    {
        return await _channels.DeliveryAsync(
            scope,
            args.GetProperty("channelId").GetGuid(),
            args.GetProperty("through").GetInt64(),
            ct);
    }

    private async Task<object> OpenChannelFromArgsAsync(AuthorizedScope scope, JsonElement args, CancellationToken ct)
    {
        var channelType = args.GetProperty("channelType").GetString()!;
        Guid? campaignId = args.TryGetProperty("campaignId", out var c) && c.ValueKind != JsonValueKind.Null ? c.GetGuid() : null;
        Guid? workPackageId = args.TryGetProperty("workPackageId", out var w) && w.ValueKind != JsonValueKind.Null ? w.GetGuid() : null;
        var id = await _channels.OpenAsync(scope, channelType, campaignId, workPackageId, ct);
        return new { id };
    }

    private async Task<object> RegisterRuntimeFromArgsAsync(AuthorizedScope scope, JsonElement args, CancellationToken ct)
    {
        var capabilities = new List<string>();
        if (args.TryGetProperty("capabilities", out var caps) && caps.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in caps.EnumerateArray())
                capabilities.Add(item.GetString() ?? string.Empty);
        }

        var registration = new RuntimeRegistration(
            scope.ActorId.Value,
            args.GetProperty("runtimeClass").GetString()!,
            args.GetProperty("protocolVersion").GetString()!,
            capabilities,
            args.GetProperty("attestationRef").GetString()!,
            OptionalString(args, "executionLocation"),
            OptionalString(args, "provider") ?? "customer",
            OptionalString(args, "workspaceProvider"),
            OptionalString(args, "billingMeter"));
        var id = await _runtimeRegistry.RegisterAsync(scope, registration, ct);
        return new { id };
    }

    private async Task<object> ReleaseLeaseFromArgsAsync(
        AuthorizedScope scope, Guid runtimeId, JsonElement args, CancellationToken ct)
    {
        await _leases.ReleaseAsync(
            scope,
            args.GetProperty("leaseId").GetGuid(),
            args.GetProperty("expectedFence").GetInt64(),
            runtimeId,
            ct);
        return new { released = true };
    }

    private async Task<object> SubmitChangeSetFromArgsAsync(AuthorizedScope scope, JsonElement args, CancellationToken ct)
    {
        var paths = args.TryGetProperty("changedPaths", out var p) && p.ValueKind == JsonValueKind.Array
            ? p.EnumerateArray().Select(x => x.GetString() ?? string.Empty).ToArray()
            : Array.Empty<string>();
        var id = await _codebases.RecordChangeSetAsync(scope, new ChangeSetDraft(
            args.GetProperty("workPackageId").GetGuid(),
            args.GetProperty("codebaseTargetId").GetGuid(),
            args.GetProperty("providerRef").GetString()!,
            args.GetProperty("commitSha").GetString()!,
            paths), ct);
        return new { changeSetId = id };
    }

    private async Task<object> ReportWorkthroughFromArgsAsync(AuthorizedScope scope, JsonElement args, CancellationToken ct)
    {
        if (args.ValueKind != JsonValueKind.Object)
            throw new ArgumentException("report_workthrough arguments must be a JSON object.");

        Guid? changeSetId = args.TryGetProperty("changeSetId", out var cs) && cs.ValueKind == JsonValueKind.String
            ? cs.GetGuid()
            : null;
        var steps = args.TryGetProperty("steps", out var s) && s.ValueKind == JsonValueKind.Array
            ? s.EnumerateArray().Select(x => x.GetString() ?? string.Empty).ToArray()
            : null;
        var whatSucceeded = args.TryGetProperty("whatSucceeded", out var ws) && ws.ValueKind == JsonValueKind.String
            ? ws.GetString()
            : null;
        var blockedReason = args.TryGetProperty("blockedReason", out var br) && br.ValueKind == JsonValueKind.String
            ? br.GetString()
            : null;
        return await _status.ReportWorkthroughAsync(
            scope,
            args.GetProperty("workPackageId").GetGuid(),
            args.GetProperty("kind").GetString()!,
            args.GetProperty("outcome").GetString()!,
            whatSucceeded,
            blockedReason,
            changeSetId,
            steps,
            ct);
    }

    /// <summary>
    /// Maps expected refusals to stable JSON-RPC codes so agents can react without parsing text:
    /// -32004 not found, -32009 conflict (for example the plan moved on), -32003 forbidden,
    /// -32602 invalid arguments (with issues when available).
    /// </summary>
    private static JsonRpcError? DescribeError(Exception ex) => ex switch
    {
        NotFoundException => new JsonRpcError(-32004, ex.Message, new { kind = "not-found" }),
        ConflictException => new JsonRpcError(-32009, ex.Message, new { kind = "conflict" }),
        RelationTypeMismatchException { IsConflict: true } => new JsonRpcError(-32009, ex.Message, new { kind = "conflict" }),
        RelationTypeMismatchException => new JsonRpcError(-32602, ex.Message, new { kind = "invalid" }),
        WorkItemConcurrencyException => new JsonRpcError(-32009, ex.Message, new { kind = "conflict" }),
        McpMissingGrantException missing => new JsonRpcError(-32003, ex.Message, new
        {
            kind = "forbidden",
            reason = missing.Reason,
            requiredCapabilities = missing.RequiredCapabilities,
            activeCapabilities = missing.ActiveCapabilities,
            hint = missing.Hint,
        }),
        UnauthorizedTenantException => new JsonRpcError(-32003, ex.Message, new { kind = "forbidden" }),
        SpecDecisionRejectedException rejected => new JsonRpcError(-32602, ex.Message,
            new { kind = "invalid", issues = rejected.Issues.Select(i => new { i.Path, i.Message }) }),
        PayloadValidationException invalidPayload => new JsonRpcError(-32602,
            invalidPayload.Issues.Count == 0
                ? ex.Message
                : $"{ex.Message} {string.Join("; ", invalidPayload.Issues.Take(5).Select(i => $"{i.Path}: {i.Message}"))}",
            new { kind = "invalid", issues = invalidPayload.Issues.Select(i => new { i.Path, i.Message }) }),
        ProhibitedContentException => new JsonRpcError(-32602, ex.Message, new { kind = "prohibited-content" }),
        InvalidOperationException when ex.Message.StartsWith("Unknown tool", StringComparison.Ordinal)
            => new JsonRpcError(-32601, ex.Message, new { kind = "unknown-tool" }),
        InvalidOperationException when ex.Message.StartsWith("Method not found", StringComparison.Ordinal)
            => new JsonRpcError(-32601, ex.Message, new { kind = "method-not-found" }),
        InvalidOperationException => new JsonRpcError(-32009, ex.Message, new { kind = "conflict" }),
        ArgumentException or KeyNotFoundException or FormatException => new JsonRpcError(-32602, ex.Message, new { kind = "invalid" }),
        _ => null,
    };

    private async Task<object> RenewLeaseFromArgsAsync(
        AuthorizedScope scope, Guid runtimeId, JsonElement args, CancellationToken ct)
    {
        var leaseId = args.GetProperty("leaseId").GetGuid();
        var fence = args.GetProperty("expectedFence").GetInt64();
        var expiresAt = DateTimeOffset.Parse(args.GetProperty("expiresAt").GetString()!);
        return await _leases.RenewAsync(scope, leaseId, fence, expiresAt, runtimeId, ct);
    }

    private async Task<object> AcquireLeaseFromArgsAsync(AuthorizedScope scope, Guid runtimeId, JsonElement args, CancellationToken ct)
    {
        var request = new LeaseRequest(
            args.GetProperty("workPackageId").GetGuid(),
            runtimeId,
            args.GetProperty("resourceScope").GetString()!,
            DateTimeOffset.Parse(args.GetProperty("expiresAt").GetString()!),
            0,
            args.GetProperty("idempotencyKey").GetString()!);
        var lease = await _leases.AcquireAsync(scope, request, ct);
        var rules = AgentControls.ForAgents(await _sourceControlRules.CurrentAsync(scope.TenantId, scope.ProjectId!, ct));
        return new
        {
            lease.Id,
            lease.WorkPackageId,
            lease.RuntimeId,
            lease.ResourceScope,
            lease.Fence,
            lease.ExpiresAt,
            lease.State,
            lease.Branch,
            rules = rules.Count > 0 ? rules : null,
        };
    }

    private async Task<object> CreatePackageFromArgsAsync(AuthorizedScope scope, JsonElement args, CancellationToken ct)
    {
        var draft = new PackageDraft(
            args.GetProperty("campaignId").GetGuid(),
            args.GetProperty("baselineId").GetGuid(),
            args.GetProperty("objective").GetString()!,
            Array.Empty<Guid>(),
            Array.Empty<string>(),
            Array.Empty<string>(),
            GuidArray(args, "implementsRevisionIds"),
            GuidArray(args, "workItemIds"),
            args.TryGetProperty("specTopics", out var topics) && topics.ValueKind == JsonValueKind.Array
                ? topics.EnumerateArray().Select(t => t.GetString() ?? string.Empty).ToArray()
                : Array.Empty<string>());
        var id = await _scheduler.CreatePackageAsync(scope, draft, ct);
        return new { id };
    }

    private static Guid[] GuidArray(JsonElement args, string name) =>
        args.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.Array
            ? value.EnumerateArray().Select(v => v.GetGuid()).ToArray()
            : Array.Empty<Guid>();

    private async Task<object> ListWorkItemsFromArgsAsync(AuthorizedScope scope, CancellationToken ct)
    {
        var items = await _listWorkItems.ExecuteAsync(scope.TenantId, scope.ProjectId!, scope.ActorId, ct);
        var onGitHub = await _pullRequests.ReadAsync(scope.TenantId, scope.ProjectId!, ct);
        return new { workItems = items.Select(details => MapWorkItem(details.Item, details.DependsOn, onGitHub.For(details.Item.Id))).ToArray() };
    }

    private async Task<object> ReportWorkItemFromArgsAsync(AuthorizedScope scope, JsonElement args, CancellationToken ct)
    {
        var details = await ResolveWorkItemFromArgsAsync(scope, args, ct);

        // An agent with only ExecuteWorkflow can finish or fail what it claimed, so a worker never ends a job it cannot
        // report; reporting someone else's work, or work nobody holds, needs the planning (WriteKnowledge) grant.
        var capabilities = await McpToolAuthorization.LoadActiveCapabilitiesAsync(
            _grants, scope.TenantId, scope.ProjectId!, scope.ActorId, ct);
        if (!capabilities.Contains(DevWeave.Domain.Agents.AgentCapability.WriteKnowledge) &&
            !(details.Item.ReportedState == ReportedExecutionState.InProgress && details.Item.ReportedBy == scope.ActorId))
            throw new UnauthorizedTenantException(
                "An execution agent can only report work it currently holds. Claim it with claim_next_ready_work_item first.");

        var reason = RequireString(args, "reason");
        var expectedVersion = OptionalInt(args, "expectedVersion") ?? details.Item.Version;
        var target = ResolveReportedTarget(RequireString(args, "state"), details.Item.ReportedState);
        if (target is null)
            return MapWorkChange(details.Item, details.DependsOn, Array.Empty<WorkItemTransition>());

        var change = await _transitionWorkItem.ReportAsync(
            scope.TenantId, scope.ProjectId!, details.Item.Id, target.Value, scope.ActorId, reason, expectedVersion, ct);
        if (target.Value != ReportedExecutionState.Completed)
            return MapWorkChange(change);
        var onGitHub = await _pullRequests.ReadAsync(scope.TenantId, scope.ProjectId!, ct);
        return MapWorkChange(change.Item, change.DependsOn, change.Transitions, onGitHub.For(change.Item.Id), PullRequestAdvice.AfterFinishing(change.Item, onGitHub));
    }

    private async Task<object> ListKnowledgeQuestionsFromArgsAsync(AuthorizedScope scope, JsonElement args, CancellationToken ct)
    {
        var statusText = OptionalString(args, "status");
        var status = KnowledgeQuestionStatus.Open;
        if (!string.IsNullOrWhiteSpace(statusText) &&
            (!Enum.TryParse(statusText.Trim(), ignoreCase: true, out status) || !Enum.IsDefined(status) || int.TryParse(statusText.Trim(), out _)))
            throw new ArgumentException($"Unknown status '{statusText}'. Use Open, Answered or Withdrawn.");
        var itemId = OptionalGuid(args, "knowledgeItemId");

        var list = await _knowledgeQuestions.ListForProjectAsync(scope.TenantId, scope.ProjectId!, scope.ActorId, status,
            itemId is Guid id ? new KnowledgeItemId(id) : null, withContent: true, ct);
        return new
        {
            status = status.ToString(),
            questions = list.Select(c => new
            {
                id = c.Question.Id.Value,
                knowledgeItemId = c.Item.Id.Value,
                itemKey = c.Item.Key,
                itemTitle = c.Item.Title,
                typeId = c.Item.TypeId,
                field = c.Question.Field,
                question = c.Question.Text,
                askedAt = c.Question.AskedAt,
                askedRevisionNumber = c.Revision?.RevisionNumber,
                currentRevisionNumber = c.Item.CurrentRevisionNumber,
                itemMovedOn = c.Item.CurrentRevisionId != c.Question.RevisionId,
                content = c.Revision?.Content,
                answer = c.Question.Answer,
                answeredAt = c.Question.AnsweredAt,
                answeredByAssistant = c.AnsweredByAssistant,
            }).ToArray(),
        };
    }

    private async Task<object> AnswerKnowledgeQuestionFromArgsAsync(AuthorizedScope scope, JsonElement args, CancellationToken ct)
    {
        var questionId = OptionalGuid(args, "questionId")
            ?? throw new ArgumentException("questionId is required.");
        var answered = await _knowledgeQuestions.AnswerAsync(scope.TenantId, scope.ProjectId!, scope.ActorId,
            new KnowledgeQuestionId(questionId), RequireString(args, "answer"), ct);
        return new
        {
            id = answered.Question.Id.Value,
            knowledgeItemId = answered.Item.Id.Value,
            status = answered.Question.Status.ToString(),
            answeredAt = answered.Question.AnsweredAt,
            next = "The reviewer sees your answer next to the item and decides. Nothing about the item changed.",
        };
    }

    private async Task<object> ClaimNextReadyWorkItemFromArgsAsync(AuthorizedScope scope, JsonElement args, CancellationToken ct)
    {
        WorkPriority? minPriority = null;
        var priorityText = OptionalString(args, "minPriority");
        if (!string.IsNullOrWhiteSpace(priorityText))
        {
            if (!Enum.TryParse<WorkPriority>(priorityText.Trim(), ignoreCase: true, out var parsed) ||
                !Enum.IsDefined(parsed) || int.TryParse(priorityText.Trim(), out _))
                throw new ArgumentException($"Unknown minPriority '{priorityText}'. Use Low, Normal, High, or Critical.");
            minPriority = parsed;
        }

        var milestoneId = OptionalGuid(args, "milestoneId");
        var filter = new ReadyWorkFilter(
            milestoneId is Guid id ? new MilestoneId(id) : null,
            OptionalString(args, "milestoneKey"),
            minPriority);

        var minMinutes = OptionalInt(args, "estimateMinMinutes");
        var maxMinutes = OptionalInt(args, "estimateMaxMinutes");
        if (minMinutes is null || maxMinutes is null)
            throw new ArgumentException(
                "Report your estimate: estimateMinMinutes (fewest minutes) and estimateMaxMinutes (most minutes). " +
                "The upper bound is your deadline; the control plane escalates if you overrun it.");

        var claim = await _claimNextReadyWorkItem.ExecuteAsync(
            scope.TenantId, scope.ProjectId!, scope.ActorId, filter,
            new ClaimEstimate(TimeSpan.FromMinutes(minMinutes.Value), TimeSpan.FromMinutes(maxMinutes.Value)), ct);

        var summary = new
        {
            waitingOnDependencies = claim.WaitingOnDependencies,
            inProgress = claim.InProgress,
            completed = claim.Completed,
        };

        if (!claim.Claimed)
        {
            return new
            {
                claimed = false,
                reason = claim.Reason == NothingClaimedReason.Contended ? "contended" : "no-ready-work",
                alreadyHeld = claim.AlreadyHeld,
                needsAttention = claim.NeedsAttention,
                summary,
                hint = (claim.Reason == NothingClaimedReason.Contended
                    ? "Other writers kept changing every candidate. Ask again."
                    : claim.WaitingOnDependencies > 0
                        ? "Nothing is ready: the remaining items are waiting on dependencies that are not Completed yet."
                        : "Nothing is ready: every matching item is claimed, finished, blocked or cancelled.")
                    + (claim.NeedsAttention.Count > 0
                        ? $" {claim.NeedsAttention.Count} item(s) have had no progress for too long and are waiting on a person: {string.Join(", ", claim.NeedsAttention)}."
                        : string.Empty),
            };
        }

        object Ref(WorkItemRef r) => new { id = r.Id, key = r.Key, title = r.Title, reportedState = r.ReportedState.ToString() };
        return new
        {
            claimed = true,
            workItem = MapWorkItem(claim.Change!.Item, claim.Change.DependsOn),
            dependsOn = claim.DependsOn.Select(Ref).ToArray(),
            dependents = claim.Dependents.Select(Ref).ToArray(),
            reclaimed = claim.Reclaimed,
            previousHolder = claim.PreviousHolder,
            remainingReady = claim.RemainingReady,
            alreadyHeld = claim.AlreadyHeld,
            needsAttention = claim.NeedsAttention,
            summary,
            bundle = await BundleForClaimAsync(scope, claim.Change.Item.Id, ct),
            hint = (claim.Reclaimed
                    ? "You took this over from an agent that stopped making progress. "
                    : string.Empty)
                + "Send heartbeat_work_item while you work so it is not taken from you, release_work_item if you cannot finish, and report_work_item when it is finished or as soon as you are stuck. Humans verify and approve.",
        };
    }

    private object ClaimView(WorkItem item)
    {
        var claim = WorkClaims.Describe(item, _claimPolicy, DateTimeOffset.UtcNow);
        return new
        {
            state = claim.State.ToString(),
            holderId = claim.HolderId,
            idleMinutes = claim.Idle is null ? (int?)null : (int)claim.Idle.Value.TotalMinutes,
            expectedFinishFrom = claim.FinishFrom,
            expectedFinishBy = claim.FinishBy,
            overdueMinutes = claim.OverdueBy is null ? (int?)null : (int)claim.OverdueBy.Value.TotalMinutes,
            reclaimCount = claim.ReclaimCount,
        };
    }

    /// <summary>
    /// The bundle that comes with claimed work. The claim is already recorded, so an agent that may not read the design, or
    /// a bundle that cannot be put together, must not turn it into an error.
    /// </summary>
    private async Task<object> BundleForClaimAsync(AuthorizedScope scope, WorkItemId workItemId, CancellationToken ct)
    {
        try
        {
            return BundleProjection.Project(await _bundles.ForWorkAsync(scope.TenantId, scope.ProjectId!, scope.ActorId, workItemId, ct: ct));
        }
        catch (UnauthorizedTenantException)
        {
            return new { unavailable = "You have no ReadKnowledge grant for this project, so the design is not included. Ask a tenant Owner or Admin for it." };
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _logger.LogError(ex, "The bundle for claimed work item {WorkItemId} could not be put together", workItemId.Value);
            return new { unavailable = "The bundle could not be put together just now. The work is yours; read it with get_implementation_bundle." };
        }
    }

    private async Task<object> GetBundleFromArgsAsync(AuthorizedScope scope, JsonElement args, CancellationToken ct)
    {
        if (OptionalGuid(args, "knowledgeItemId") is { } itemId)
            return BundleProjection.Project(await _bundles.ForItemAsync(scope.TenantId, scope.ProjectId!, scope.ActorId, new KnowledgeItemId(itemId), ct: ct));
        if (OptionalGuid(args, "workItemId") is null && string.IsNullOrWhiteSpace(OptionalString(args, "key")))
            throw new ArgumentException("Provide workItemId or key for a work item, or knowledgeItemId for a design item.");
        var details = await ResolveWorkItemFromArgsAsync(scope, args, ct);
        return BundleProjection.Project(await _bundles.ForWorkAsync(scope.TenantId, scope.ProjectId!, scope.ActorId, details.Item.Id, ct: ct));
    }

    private async Task<object> HeartbeatWorkItemFromArgsAsync(AuthorizedScope scope, JsonElement args, CancellationToken ct)
    {
        var details = await ResolveWorkItemFromArgsAsync(scope, args, ct);
        var expectedVersion = OptionalInt(args, "expectedVersion") ?? details.Item.Version;
        var remainingMin = OptionalInt(args, "remainingMinMinutes");
        var remainingMax = OptionalInt(args, "remainingMaxMinutes");
        if (remainingMin is not null && remainingMax is null)
            throw new ArgumentException("Send remainingMaxMinutes with remainingMinMinutes, or neither.");
        DateTimeOffset? finishFrom = null;
        DateTimeOffset? finishBy = null;
        if (remainingMax is { } most)
        {
            if (most <= 0 || (remainingMin ?? 0) < 0 || (remainingMin ?? 0) > most)
                throw new ArgumentException("remainingMaxMinutes must be positive and at least remainingMinMinutes.");
            if (TimeSpan.FromMinutes(most) > _claimPolicy.MaxEstimate)
                throw new ArgumentException($"remainingMaxMinutes cannot exceed {(int)_claimPolicy.MaxEstimate.TotalMinutes} minutes.");
            var now = DateTimeOffset.UtcNow;
            finishFrom = now.AddMinutes(remainingMin ?? 0);
            finishBy = now.AddMinutes(most);
        }

        try
        {
            var change = await _transitionWorkItem.TouchAsync(
                scope.TenantId, scope.ProjectId!, details.Item.Id, scope.ActorId, RequireString(args, "note"), expectedVersion,
                finishFrom, finishBy, ct);
            return MapWorkChange(change);
        }
        catch (InvalidOperationException ex)
        {
            // The claim is gone or never was yours: say so as a conflict, so the agent stops instead of carrying on.
            throw new ConflictException(ex.Message);
        }
    }

    private async Task<object> ReleaseWorkItemFromArgsAsync(AuthorizedScope scope, JsonElement args, CancellationToken ct)
    {
        var details = await ResolveWorkItemFromArgsAsync(scope, args, ct);
        var expectedVersion = OptionalInt(args, "expectedVersion") ?? details.Item.Version;
        try
        {
            var change = await _transitionWorkItem.ReleaseAsync(
                scope.TenantId, scope.ProjectId!, details.Item.Id, scope.ActorId, RequireString(args, "reason"), expectedVersion, ct);
            return MapWorkChange(change);
        }
        catch (InvalidOperationException ex)
        {
            throw new ConflictException(ex.Message);
        }
    }

    private async Task<object> UpdateWorkItemPlanStateFromArgsAsync(AuthorizedScope scope, JsonElement args, CancellationToken ct)
    {
        var details = await ResolveWorkItemFromArgsAsync(scope, args, ct);
        var reason = RequireString(args, "reason");
        var expectedVersion = OptionalInt(args, "expectedVersion") ?? details.Item.Version;
        var target = ParsePlannedState(RequireString(args, "state"));
        if (target == details.Item.PlannedState)
            return MapWorkChange(details.Item, details.DependsOn, Array.Empty<WorkItemTransition>());

        var change = await _transitionWorkItem.ChangePlannedAsync(
            scope.TenantId, scope.ProjectId!, details.Item.Id, target, scope.ActorId, reason, expectedVersion, ct);
        return MapWorkChange(change);
    }

    private async Task<object> RecordTestResultFromArgsAsync(AuthorizedScope scope, JsonElement args, CancellationToken ct)
    {
        var details = await ResolveWorkItemFromArgsAsync(scope, args, ct);
        if (!args.TryGetProperty("succeeded", out var succeeded) || succeeded.ValueKind is not (JsonValueKind.True or JsonValueKind.False))
            throw new ArgumentException("succeeded is required: true or false.");
        var criterion = OptionalGuid(args, "criterionItemId") ?? throw new ArgumentException("criterionItemId is required.");
        var result = new TestResult(
            details.Item.Id.Value, RequireString(args, "criterionKey"), succeeded.GetBoolean(), RequireString(args, "checked"),
            RequireString(args, "happened"), RequireString(args, "notChecked"), OptionalInt(args, "passed") ?? 0,
            OptionalInt(args, "failed") ?? 0, OptionalInt(args, "skipped") ?? 0, OptionalString(args, "commitSha"), OptionalString(args, "runUrl"));
        var record = await _recordTestResult.ExecuteAsync(scope, details.Item, criterion, result, ct);
        return new { evidenceId = record.Id.Value, criterion = record.RelatedCriterion, reviewState = record.ReviewState.ToString(), note = "A person accepts or refuses it in Studio." };
    }

    private async Task<WorkItemDetails> ResolveWorkItemFromArgsAsync(AuthorizedScope scope, JsonElement args, CancellationToken ct)
    {
        var listed = await _listWorkItems.ExecuteAsync(scope.TenantId, scope.ProjectId!, scope.ActorId, ct);
        var id = OptionalGuid(args, "workItemId");
        var key = OptionalString(args, "key");
        if (id is null && string.IsNullOrWhiteSpace(key))
            throw new ArgumentException("Provide workItemId or key from list_work_items.");

        WorkItemDetails? match = null;
        if (id is Guid itemId)
            match = listed.FirstOrDefault(row => row.Item.Id.Value == itemId);
        if (match is null && !string.IsNullOrWhiteSpace(key))
            match = listed.FirstOrDefault(row =>
                string.Equals(row.Item.Key, key, StringComparison.OrdinalIgnoreCase));
        return match ?? throw new NotFoundException(
            $"Work item '{id?.ToString() ?? key}' was not found within project '{scope.ProjectId}'.");
    }

    private static ReportedExecutionState? ResolveReportedTarget(string raw, ReportedExecutionState current)
    {
        var token = NormalizeStateToken(raw);
        if (token is "notdone")
        {
            return current is ReportedExecutionState.Completed or ReportedExecutionState.Failed
                ? ReportedExecutionState.InProgress
                : null;
        }

        var state = token switch
        {
            "completed" or "complete" or "done" => ReportedExecutionState.Completed,
            "notstarted" or "todo" => ReportedExecutionState.NotStarted,
            "inprogress" or "wip" or "started" => ReportedExecutionState.InProgress,
            "blocked" => ReportedExecutionState.Blocked,
            "failed" or "fail" => ReportedExecutionState.Failed,
            _ => throw new ArgumentException(
                $"Unknown reported state '{raw}'. Use NotStarted, InProgress, Blocked, Completed, Failed, done, or not-done."),
        };
        return state == current ? null : state;
    }

    private static PlannedWorkState ParsePlannedState(string raw)
    {
        var token = NormalizeStateToken(raw);
        return token switch
        {
            "planned" => PlannedWorkState.Planned,
            "ready" => PlannedWorkState.Ready,
            "inprogress" or "wip" or "started" => PlannedWorkState.InProgress,
            "blocked" => PlannedWorkState.Blocked,
            "cancelled" or "canceled" => PlannedWorkState.Cancelled,
            _ => throw new ArgumentException(
                $"Unknown planned state '{raw}'. Use Planned, Ready, InProgress, Blocked, or Cancelled."),
        };
    }

    private static string NormalizeStateToken(string raw) =>
        raw.Trim().Replace("-", "", StringComparison.Ordinal).Replace("_", "", StringComparison.Ordinal)
            .Replace(" ", "", StringComparison.Ordinal).ToLowerInvariant();

    private object MapWorkItem(WorkItem item, IReadOnlyList<WorkItemId> dependsOn, IReadOnlyList<PullRequestView>? pullRequests = null) => new
    {
        claim = ClaimView(item),
        id = item.Id.Value,
        key = item.Key,
        title = item.Title,
        description = item.Description,
        milestoneId = item.MilestoneId?.Value,
        ownerId = item.OwnerId?.Value,
        dueAt = item.DueAt,
        priority = item.Priority.ToString(),
        plannedState = item.PlannedState.ToString(),
        reportedState = item.ReportedState.ToString(),
        verificationState = item.VerificationState.ToString(),
        approvalState = item.ApprovalState.ToString(),
        version = item.Version,
        dependsOn = dependsOn.Select(d => d.Value).ToArray(),
        pullRequests = pullRequests is { Count: > 0 } ? pullRequests.Select(PullRequestAdvice.ForAgent).ToArray() : null,
        createdAt = item.CreatedAt,
        updatedAt = item.UpdatedAt,
    };

    private object MapWorkChange(WorkItemChange change) =>
        MapWorkChange(change.Item, change.DependsOn, change.Transitions);

    private object MapWorkChange(WorkItem item, IReadOnlyList<WorkItemId> dependsOn,
        IReadOnlyList<WorkItemTransition> transitions, IReadOnlyList<PullRequestView>? pullRequests = null, string? note = null) => new
    {
        item = MapWorkItem(item, dependsOn, pullRequests),
        note,
        transitions = transitions.Select(t => new
        {
            id = t.Id.Value,
            workItemId = t.WorkItemId.Value,
            dimension = t.Dimension.ToString(),
            fromState = t.FromState,
            toState = t.ToState,
            actorId = t.ActorId.Value,
            reason = t.Reason,
            recordedAt = t.RecordedAt,
            version = t.Version,
        }).ToArray(),
    };

    private static string RequireString(JsonElement args, string name)
    {
        if (!args.TryGetProperty(name, out var value) || value.ValueKind != JsonValueKind.String
            || string.IsNullOrWhiteSpace(value.GetString()))
            throw new ArgumentException($"{name} is required.");
        return value.GetString()!;
    }

    // A tool whose arguments are all optional may be called without any.
    private static string? OptionalString(JsonElement args, string name)
    {
        if (args.ValueKind != JsonValueKind.Object || !args.TryGetProperty(name, out var value) || value.ValueKind is JsonValueKind.Null or JsonValueKind.Undefined)
            return null;
        return value.ValueKind == JsonValueKind.String ? value.GetString() : throw new ArgumentException($"{name} must be a string.");
    }

    private static Guid? OptionalGuid(JsonElement args, string name)
    {
        if (args.ValueKind != JsonValueKind.Object || !args.TryGetProperty(name, out var value) || value.ValueKind is JsonValueKind.Null or JsonValueKind.Undefined)
            return null;
        if (value.ValueKind == JsonValueKind.String)
            return Guid.TryParse(value.GetString(), out var parsed)
                ? parsed
                : throw new ArgumentException($"{name} must be a UUID.");
        return value.GetGuid();
    }

    private static int? OptionalInt(JsonElement args, string name)
    {
        if (args.ValueKind != JsonValueKind.Object || !args.TryGetProperty(name, out var value) || value.ValueKind is JsonValueKind.Null or JsonValueKind.Undefined)
            return null;
        return value.GetInt32();
    }

    private async Task<object> DescribeBaselineFromArgsAsync(AuthorizedScope scope, JsonElement args, CancellationToken ct)
    {
        return await _baselines.DescribeAsync(scope, args.GetProperty("baselineId").GetGuid(), ct);
    }

    private static (string Name, object Descriptor) NamedTool(string name, string description, object properties, string[] required) =>
        (name, Tool(name, description, properties, required));

    private static object Tool(string name, string description, object properties, string[] required) => new
    {
        name,
        description,
        inputSchema = new
        {
            type = "object",
            properties,
            required
        }
    };

    private static object UuidProp() => new { type = "string", format = "uuid" };
    private static object StringProp() => new { type = "string" };
    private static object IntProp() => new { type = "integer" };
    private static object StringProp(string description) => new { type = "string", description };
    private static object ArrayOf(object items, string description) => new { type = "array", description, items };
    private static object ObjectSchema(object properties, string[] required) => new { type = "object", properties, required };

    /// <summary>
    /// MCP tools/call must return a CallToolResult object. JSON-RPC <c>result</c> cannot be a
    /// JSON array; <c>structuredContent</c> also has to be an object. Named payload fields are
    /// copied onto <c>result</c> so clients that read <c>result.channels</c> (instead of
    /// <c>result.structuredContent.channels</c>) still work.
    /// </summary>
    private object ToCallToolResult(object payload)
    {
        var structured = EnsureStructuredObject(payload);
        var json = JsonSerializer.SerializeToElement(structured, _options);
        var result = new Dictionary<string, object?>
        {
            ["content"] = new object[]
            {
                new { type = "text", text = json.GetRawText() },
            },
            ["structuredContent"] = structured,
            ["isError"] = false,
        };
        if (json.ValueKind == JsonValueKind.Object)
        {
            foreach (var property in json.EnumerateObject())
            {
                if (property.Name is "content" or "structuredContent" or "isError")
                    continue;
                // A bundle is long, and no client looks for it here: once in the text and once in structuredContent is enough.
                if (property.Name is "bundle" or "sections")
                    continue;
                result[property.Name] = property.Value.Clone();
            }
        }

        return result;
    }

    private static object EnsureStructuredObject(object payload)
    {
        switch (payload)
        {
            case JsonElement { ValueKind: JsonValueKind.Object }:
                return payload;
            case JsonElement { ValueKind: JsonValueKind.Array } array:
                return new { items = array };
            case JsonElement other:
                return new { value = other };
            case string text:
                return new { value = text };
            case IDictionary:
                return payload;
            case Array array:
                return new { items = array };
            case System.Collections.IEnumerable enumerable:
                return new { items = enumerable };
            default:
                return payload;
        }
    }
}
