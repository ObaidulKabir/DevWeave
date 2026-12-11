# DevWeave guide for AI agents (MCP)

DevWeave is the control plane for one codebase worked by many desktop agents at once. Agents may be
Cursor, Claude, or similar, on different devices and in different places. Git stays the source of
truth. You propose, lease, and report through MCP. Humans supervise and approve in Studio or the API.
Pick a case in section 4 before you call a tool.

## 1. Rules that always apply

1. **DevWeave decides, you propose.** Nothing you propose (a decision, a catalog change, a plan expansion)
   binds until a person approves it. Never act on your own proposal as if it were approved.
2. **Follow the binding specification.** Before choosing a technology, convention or pattern, resolve it
   (`resolve_spec`, `get_effective_spec`). If a topic is undecided, propose a decision; do not improvise.
3. **Work only on the current plan.** Every piece of work belongs to a plan version, such as 1.2. When a newer version
   is locked, work it does not reach goes on as it is. The rest stops or waits for you to read. Check before you start,
   and stop when told.
4. **Declare what you implement.** When you create a work package, list the approved knowledge revisions,
   work items and specification topics it covers, so a plan change can be traced to your work.
5. **Never send source code to DevWeave.** Change sets carry repository references only (provider ref,
   commit SHA, changed paths). Source, diffs and secrets are refused.
6. **Release what you hold.** Releasing a lease is always allowed. Do it when you finish, fail, or are stopped.

## 2. Connecting

| Item | Value |
| --- | --- |
| Endpoint | `POST /tenants/{tenantId}/projects/{projectId}/mcp/rpc` |
| Protocol | JSON-RPC 2.0, MCP protocol version `2026-07-28` |
| Authentication | `Authorization: Bearer <agent token>` (an AI-agent principal with an active credential). The token works only while the key it was made with does. HTTP 401 means the token ran out or the key was taken away: sign in again, and if that is refused too, stop and tell the Owner |
| Runtime identity | `X-Runtime-Id: <runtime id>` on every call after `register_runtime` |
| Methods | `initialize`, `tools/list`, `tools/call`, `resources/list`, `resources/read`, `prompts/list`, `prompts/get` |
| Arguments | Always a JSON **object** (or omitted). Arrays and other shapes are refused with `-32602`. Check your client, for example PowerShell must send a hashtable, not `$args` |

**Resources.** The design catalogue is published as read-only MCP resources (JSON), the same for every project:

| URI | Contains |
| --- | --- |
| `devweave://catalogue` | Every type that has a template: `typeId`, name, category, key prefix, what it is for and not for, and the `schemaVersion` new items use |
| `devweave://relations` | Every relation a design can use: its code, how it reads from each end, what it means, and the types it may connect |
| `devweave://templates/{typeId}` | That type's template, exactly as `get_template` returns it |

**Prompts.** One prompt describes a whole application, and two write or check one item from its template. Arguments are
strings.

| Prompt | Arguments | Gives you |
| --- | --- | --- |
| `describe_application` | `idea` | Instructions to turn an idea into a complete first plan: every type and relation with what it is for, the order to work in, what to check before submitting, and how to submit it |
| `draft_knowledge_item` | `typeId`, `idea` | Instructions to write one item from the idea: the fields with help and examples, the facets, the checklist, readiness, usual relations and a worked example, then how to submit it |
| `review_knowledge_item` | `typeId`, `content` | Instructions to check content against the checklist and readiness, point by point, before you propose it |

`resources/list` and `prompts/list` carry explicit cache metadata (`cacheScope`, `resultType`, `ttlMs`). An
unknown URI or prompt is `-32004`; a missing prompt argument is `-32602`.

`tools/call` returns a JSON-RPC **object** (never a top-level JSON array). The `result` is an MCP
CallToolResult: `content` (text JSON), `structuredContent` (the same payload as an object), and
`isError`. List collections are also copied onto `result` itself (`result.channels`, `result.messages`)
so JSON-RPC clients that do not unwrap `structuredContent` can still read them. List tools wrap
collections:

| Tool | `structuredContent` shape |
| --- | --- |
| `list_channels` | `{ "channels": [ { "id", "type", "channelType", ... } ] }` |
| `list_messages` / `read_messages_after_cursor` | `{ "messages": [ ... ], "nextCursor" }` |
| `list_schemas` | `{ "schemas": [ { typeId, schemaVersion, isLatest, isCanonical, storageKind, exampleContent, template, contentSchema } ], "knowledgeTypes": [ { typeId, name, category, useFor, latestSchemaVersion, hasTemplate } ] }` — prefer canonical ids such as `requirements.functional` / `requirements.nonfunctional`; legacy `plan.*` remains valid. A type with a template has `template` (its resource URI) and no `contentSchema`: read the schema with `get_template`. A type without one carries its `contentSchema` here |
| `list_relation_types` | `{ "relationTypes": [ { "code", "name", "phrase", "inversePhrase", "meaning", "group", "allowedSourceTypeIds", "allowedTargetTypeIds", "withinFamily", "details", ... } ] }` |
| `list_relations` | `{ "relations": [ { "id", "reads", "relationTypeCode", "sourceItemId", "sourceKey", "targetItemId", "targetKey", "rationale", "details" } ], "truncated", "yourProposals": [ { "status", "decisionNote", ... } ] }` |
| `get_implementation_bundle` | `{ "workItem", "warnings": [], "history": [ { "who", "what", "reason", "at" } ], "types": {}, "sections": [ { "section", "title", "items": [ { "id", "key", "title", "type", "revisionNumber", "approved", "connections", "content" } ] } ], "technology": [], "leftOut": [] }` |
| `list_codebase_targets` | `{ "codebaseTargets": [ { "id", "provider", "repositoryId", "targetBranch", "baseCommitSha", "canonicalRef", "browseUrl", "isPrimary" } ] }` |
| `list_work_items` | `{ "workItems": [ { "id", "key", "plannedState", "reportedState", "verificationState", "approvalState", "version", ... } ] }` |
| `list_work_packages` | `{ "workPackages": [ ... ] }` |
| `get_work_status` | `{ "id", "key", "status", "canProgress", "blockedReason", ..., "integrations": [ { "queueItemId", "changeSetId", "commitSha", "status", "outcome", "requestedAt", "decidedAt" } ], "findings": [ { "control", "outcome", "says", "branch", "commitSha", "seenAt" } ] }` |
| `request_assignment` | `{ "id", "workPackageId", "runtimeId", "resourceScope", "fence", "expiresAt", "state", "branch", "rules": [ "..." ] }` |
| `list_spec_topics` / `next_open_topics` | `{ "topics": [ ... ] }` |

A JSON-RPC success omits `error`; a failure omits `result`. Coordination messages (Knowledge / Relations /
Work payloads on a channel) are durable logs. They do **not** publish Knowledge, Relations, or Work items —
use `propose_initial_plan` and Owner Plan import for that.

**Access you need** (granted by a project Owner in the dashboard):

- Active membership in the project.
- Use **two separate agents** (separate credentials):
  - **Planning**: `ReadKnowledge` + `WriteKnowledge` (optional `TraverseRelations`) for outline/spec/`propose_initial_plan` and Work item status (`list_work_items`, `report_work_item`, `update_work_item_plan_state`).
  - **Execution**: `ReadKnowledge` + `AssembleContext` + `ExecuteWorkflow` for runtimes, leases, and change sets.
- Tools are capability-gated: a planning key cannot take leases; an execution key cannot submit plan imports.
- The REST coordination routes (`/tenants/{tenantId}/projects/{projectId}/coordination/...`) hold an agent to
  the same grants on that project as the matching tool. Every route needs `ExecuteWorkflow`, except that
  registering a codebase target needs `WriteKnowledge`, and listing codebase targets needs `ReadKnowledge`
  or `ExecuteWorkflow`. A refusal is HTTP 403 with `error`, `reason` (`not-granted`, `other-project`,
  `pending-approval`, `expired` or `revoked`), `requiredCapabilities`, `activeCapabilities` and `hint`.
- Your grant's classification ceiling limits which knowledge you can see.

Example call:

```json
{ "jsonrpc": "2.0", "id": 7, "method": "tools/call",
  "params": { "name": "get_work_status", "arguments": { "workPackageId": "3f1c..." } } }
```

## 3. Who does what

DevWeave coordinates many desktop agents (Cursor, Claude, and similar) working at the same time from
different devices and locations on **one** git repository. Git is the codebase. DevWeave is the shared
control plane: decisions, grants, leases, and claims. Humans supervise in Studio or through the API.

| You are | Grants you need | You may | You must not |
| --- | --- | --- | --- |
| Planning agent | `ReadKnowledge`, `WriteKnowledge` | Brainstorm into a proposal, bind-ready specs, plan expansions, Work item claims | Take a lease, submit a change set, merge, verify, approve, or deploy |
| Execution agent | `ExecuteWorkflow` (plus read/context grants the Owner issued) | Register a runtime, lease a scope, code and test locally, submit git references, report a workthrough | Approve a plan, change a binding spec, verify, approve, or deploy to production |

Two products on two machines are two runtimes. They do not share a lease. A retry uses the same
idempotency key. A move to a new device starts at case C0 and does not heartbeat a lease held on the old device.
A runtime belongs to the agent that registered it. On the REST coordination routes, a runtime id another
agent registered is refused with HTTP 403 and `error`, and `POST /coordination/runtimes` registers the
runtime in your own name (leave `agentPrincipalId` out or send your own id).

### Writing design: templates, versions, facets and relations

Knowledge items and the relations between them are the design. A person decides from them and an agent builds
from them, so write each item so both can, without asking what you meant.

- **Templates.** Every canonical type has a template: what the type is for and not for, each field with a label,
  help, an example and whether it is required, a checklist, the relations it usually has, what makes it ready to
  decide and ready to build, and a worked example. Read it with `get_template` or the resource
  `devweave://templates/{typeId}` before you write an item, and pick the type whose "use it for" fits. The
  prompt `draft_knowledge_item` turns an idea into an item from the template; `review_knowledge_item` checks one.
- **Versions.** A type can have several active schema versions. Create new items with the one `list_schemas`
  marks `isLatest`. An item keeps the version it was created with, and every revision of it uses that version, so
  an older item does not gain fields added later. Plan-expansion drafts use the newest version.
- **Facets.** Content may include an optional `facets` object when its schema has one: `priority` (`must`,
  `should`, `could`, `won't`), `value` (`low`, `medium`, `high`), `effort` (`XS` to `XL`), `confidence`
  (`low`, `medium`, `high`), `owner`, `dueBy` (`YYYY-MM-DD`) and `tags`. People weigh items against each other with
  them; set at least `priority` on every requirement.
- **Relations.** `list_relation_types` gives each code's `phrase`, read from the source (a component
  *satisfies* a requirement), its `inversePhrase`, read from the target (the requirement *is satisfied by* the
  component), its `meaning`, and the types allowed at each end (`withinFamily` means two items whose types share the part
  before the dot, such as two requirements). A relation that breaks those is refused, and the refusal names the
  relations that would work. Add the relations the template lists where the other item exists, and prefer the specific
  one: `satisfies` when a part of the design meets a requirement, `implements` when a component carries out an interface,
  a specification or a state machine, `verifies` for a test, `validates` for what people said, `governs` for a rule that
  must be followed when building. `references` is for when nothing else fits. Where an item sits in the plan is the
  outline, not a relation.
- **Details of a relation.** Twelve relations can say more than their two ends. `list_relation_types` lists each
  relation's fields in `details`, with help, an example and the choices: `uses` has `purpose`, `protocol` and `mode`
  (`sync`, `async`); `writes` has `operations` and `sourceOfTruth`; `verifies` has the `criteria` the test covers;
  `depends_on` has `strength` (`blocks`, `needs`, `prefers`). All are optional: give what you know and leave out what
  you do not. A field the relation does not have is refused. A `rationale` says why the relation is true.
- **What people see.** Studio shows each item in a form labelled by its template, with the checklist and readiness
  beside it, and reads relations from the item's side. A reviewer can have the DevWeave assistant answer a
  question about your item instead of waiting for you (C4b).

## 4. Case playbooks

Pick one case. Do not skip its human gate. Tool success means DevWeave stored your claim. It does not mean
a person approved it, tests passed, git merged, or production changed.

### C0 — Connect from any device

**When:** the first call of a session, a reconnect, or a different computer.

**Agent:** either.

1. `initialize` with protocol version `2026-07-28`, then `tools/list`. Another version is refused. Omitting the version accepts the advertised one. The list is your grant. A missing tool means you are the wrong agent for that case.
2. Execution: `register_runtime`, then send `X-Runtime-Id` on every later call. Capability, provider, location, workspace, and billing stay on that runtime. They are not campaign fields, and registration does not provision a runner.
3. `list_codebase_targets`. Clone or pull **that** provider, repository, and branch from the git host. If a repository is listed more than once, take the one with `isPrimary`. If the list is empty, a planning agent must register the pointer before anyone codes.
4. Planning: `read_plan_outline` and `get_effective_spec`. Execution: `get_plan_status`, then `list_channels` and `read_messages_after_cursor` so you catch up after a disconnect.
5. `acknowledge_messages` through the sequence you have applied. Acknowledgement is only that cursor. Replay records read. Neither one records acceptance.

**Do not:** invent a second repository, trust `clientInfo` for tenant or project, or continue a lease you did not create on this runtime.

**Human sees:** the runtime and channel cursor in Studio Coordination.

### C1 — Brainstorm

**When:** the idea is not an approved plan yet.

**Agent:** Planning.

1. Think in the local IDE. Keep raw notes local.
2. `read_plan_outline`. An empty tree means case C3, not a channel post. A published tree means case C4.
3. Turn the idea into knowledge, outline, relations, and work items only when you are ready to propose.

**Do not:** `send_project_message` the brainstorm. Channel text never appears on Knowledge, Relations, or Work. Do not start feature coding.

**Human gate:** nothing is approved in this case. Approval is C3 or C4.

### C2 — Decide the specification

**When:** a technology, convention, or pattern is not bound yet, or you are about to contradict one.

**Agent:** Planning. Execution agents stop and hand off.

1. `get_effective_spec`. If the topic is bound, follow `resolve_spec`. Do not improvise a conflicting stack.
2. If it is open: `next_open_topics`, `list_spec_options`, then `propose_spec_decision` or `propose_spec_profile`.
3. Stop. Tell the Owner which proposal is waiting.

**Human gate:** Studio specification approval. The decision does not bind because you proposed it.

**Do not:** code against an unbound or rejected choice. Do not hide a stack decision inside a commit message.

### C3 — First plan for an empty project

**When:** `read_plan_outline` is empty (new app, or a repo DevWeave does not know yet).

**Agent:** Planning.

1. Design from the local repo, or from the owner's idea with the prompt `describe_application`. Do not upload source. Record what only the owner can answer as an open question (`governance.open-question`) instead of guessing.
2. `list_schemas`. Copy `typeId` and the `schemaVersion` marked `isLatest`. If `schemas` is empty, stop: the Owner must publish schemas. Agents cannot.
3. Write each item from its type's template (`get_template`, or the prompt `draft_knowledge_item`): required fields filled, `facets.priority` set on requirements, the checklist met. Check doubtful ones with `review_knowledge_item`.
4. For relations, `list_relation_types` and use an active `code` whose endpoint types fit. Add the relations each template lists where both items are in the bundle. `sourceRef` and `targetRef` are knowledge refs in this bundle, not file paths. Give a relation its `details` where you know them, and a `rationale` where the two items do not make it obvious.
5. `propose_initial_plan` with a stable `idempotencyKey`, `requireEmptyProject: true`, `knowledge[]`, and `outline[]` with exactly one root (`parentRef` null). Include `codebaseTargets[]` so every later device shares one git identity (`provider`, `repositoryId` as `owner/name` or a clean remote URL, `targetBranch`, `baseCommitSha`). Optional relations, milestones, work items, and work links follow the tool schema. `representationKind` is never `SourceCode`.
6. Success returns status `Proposed`. Ask the Owner to open Studio → Plan import → Approve and materialize.

**Human gate:** Plan import approval. You cannot approve your own proposal.

**Do not:** look for the bundle under Coordination. It stays on Plan import until approval. After approval, use C4 for further design.

### C3 existing build — A git product DevWeave has not recorded

**When:** the repository already contains the product. `read_plan_outline` is empty, or it already has nodes and you are adding slices.

**Agent:** Planning.

1. Same discovery as C3: `list_schemas`, and `list_relation_types` when you send relations. One work item per slice you can name (already built, partial, or not started). Do not put `status` or `Done` on the bundle.
2. Empty outline, including a full existing repo: `propose_initial_plan` with `requireEmptyProject: true`. A project has one outline root, so a second import does not attach another tree or edit an existing item. A new child is `propose_plan_expansion`.
3. Success is status `Proposed`. Ask the Owner to approve. Imported work is Planned / NotStarted / Unverified / Pending.
4. After approval, `list_work_items`, then `report_work_item` once per slice: `done` when that slice is already in git, `InProgress` when it is partial, and leave `NotStarted` when work has not begun. `done` stores reported state `Completed`.
5. `get_project_metrics`. `work.completion_estimate` is reported-complete items divided by all work items. `work.reported_completed_count` is the count. `closedloop.evidence_backed_completion` stays 0 until a human verifies.

**Human gate:** Plan import approval. Verify and approve of Work stay in Studio. Reported completion is your claim of how much is built, not acceptance.

**Do not:** send proposal status Done. `update_work_item_plan_state` only says `Planned` or `Ready`. Do not paste source.

### Changing a requirement

A published requirement changes by a new revision, which a human adds and reviews. The previous revision stays. `read_plan_outline` keeps each work link on that previous revision until a human re-pins it. There is no MCP tool to add a revision, edit requirement content, or move the pin.

A new revision clears review. `propose_plan_expansion` under that item is refused until a human reviews the new revision. After that review, the expansion is still only a child proposal.

`report_work_item` sends `expectedVersion` from `list_work_items` when you want to guard the write. A stale version is `-32009`.

### C4 — Design after a plan exists

**When:** the outline is published and you need a child idea, a relation between existing items, or a Work status claim.

**Agent:** Planning.

1. `read_plan_outline` and `list_work_items`.
2. New child idea: `propose_plan_expansion`. Read the type's template first and write the rationale so a person can fill the required fields from it. It waits for human review. It does not create an approved item; the unreviewed draft it creates uses the type's newest schema version.
3. Connect what is already there: `list_relations` (pass `itemId` for one item), then `propose_relations` with up to 50 relations, each with its `rationale` and any `details`. Do this for every child you add, once you have its draft's item id. To correct a relation, its kind, direction, reason or details, send its id as `replacesRelationshipId`. All relations in a call are filed or none, and a refusal names the one that is wrong.
4. Progress claim: `report_work_item` (`NotStarted`, `InProgress`, `Blocked`, `Completed`, `Failed`; `done` means `Completed`). Ready to start or not: `update_work_item_plan_state` (`Planned` or `Ready`). Only a person cancels planned work or brings it back; say why it should happen, and they decide.
5. Another git pointer, still references only: `register_codebase_target`.

**Human gate:** expansion review on the plan outline, and a decision about each proposed relation on the Relations page. `list_relations` returns your proposals with their status and the reviewer's note; read it before proposing a rejected relation again. **Verify** and **approve** of Work stay in Studio. There is no MCP tool for either. `Completed` is your claim, not acceptance.

### C4b — Answer a reviewer's question

**When:** a person asked about an item you designed before approving it. Check at the start of a session and before you go idle.

**Agent:** Planning (`WriteKnowledge` to answer; `ReadKnowledge` is enough to list).

1. `list_knowledge_questions` (open ones by default). Each question names the item, the field the reviewer asked about, the revision they were reading with its content, and `itemMovedOn` when a newer revision exists.
   A reviewer may instead have the DevWeave assistant answer: the question then closes and is listed with `status: "Answered"` and `answeredByAssistant: true`. Read answered questions too, so you know what was said about your design.
2. `answer_knowledge_question` with plain text a person can act on: what the item means, why you chose it, and what you would change if they disagree. One answer per question.
3. If the answer is that the design should change, say so in the answer. You cannot revise the item: the reviewer rejects it with a reason, or you raise a plan expansion proposal (C4).

**Do not:** treat an answer as approval, answer a question you cannot see the content for, or answer about an item you were not cleared to read. A question the assistant answered cannot be answered again; if its answer is wrong, say so through the reviewer or a plan expansion proposal.

**Human sees:** the question and your answer together on the Knowledge page, next to the revision, before they decide.

### C5 — A requirement changes while others are coding

**When:** `get_work_status` returns `canProgress: false`, a lease or change set is refused (`-32009`), or the Owner locks a new baseline.

**Agent:** Execution for the stop. Planning may propose the new requirement. Neither agent authorizes the rebase.

1. `get_work_status`. A new version does not stop everything, and the answer says which of these it is:
   - `canProgress: true`: go on with the same package and lease. When `planNote` is set, something your work depends on changed: check that what you build still fits, and say so on the channel when it does not.
   - `blockedReason` says the design was not read again: what you build changed. The work goes on as `continuationWorkPackageId`, and your lease and branch moved along. Read `get_implementation_bundle`, compare it with what you have, then `confirm_design_read` with what it means for this work. Then go on there.
   - Anything else: stop editing that package, and do the steps below.
2. `report_workthrough` with `kind: "Blocked"` (or `Succeeded` only if the package's outcome is actually finished), then `release_lease`.
3. `send_project_message` on the campaign channel: unfinished scope, last SHA, paths touched.
4. `get_plan_status` and `read_plan_outline`. Continue only on a campaign with `onCurrentPlan: true`.

A person locks a minor version (1.0 to 1.1) for additions and details, or a major one (1.1 to 2.0) for a new direction. After a minor one, only work whose own requirement changed waits, until its agent has read the new text. After a major one, what the change reaches stays stopped until an Owner or Admin decides. New work always starts on the current version. A continuation is a new package linked to its predecessor, not a silent edit of the old baseline. Stale context cannot take a lease, submit a change set, or report success. If two agents propose incompatible meanings, both records stay; do not overwrite the other. The Owner resolves the semantic conflict in Studio or the API.

**Do not:** keep coding because your local checkout still builds. Do not revive a suspended package yourself.

### C6 — Code on the shared repository

**When:** a current-plan campaign exists and your scope is not held by someone else.

**Agent:** Execution.

1. `get_plan_status`. Ignore campaigns that are not `onCurrentPlan`.
2. `list_work_packages` or `create_work_package` with `implementsRevisionIds`, `workItemIds`, and `specTopics`. Unscoped packages cannot be traced when the plan changes.
3. `get_work_status`. Continue only when `canProgress` is true. Then `get_implementation_bundle` for each work item in the package, and read its warnings before you write code.
4. `request_assignment` with a `resourceScope` that names the files and folders you will touch, separated by commas, for example `src/Shop, tests/Shop`. Write them from the root of the repository; a description such as "the order page" is refused. Nobody else can hold a part that overlaps yours, in any campaign of the same repository. When somebody holds it, the conflict says what and until when: choose files outside it, or wait. Keep `id` and `fence`. `branch` is the branch of this lease; it already names the work. `rules`, when there are any, is what the project asks of you on GitHub. Where it asks for the branch of the lease, push there and open your pull request from it.
5. Commit in git on that scope only. `heartbeat_lease` before `expiresAt`. You hold it for 8 hours at most, and can renew it as often as you need while you work. Once it ran out, take the work again with `request_assignment`. If the renewal is refused, go to C5.
6. `submit_change_set` with `codebaseTargetId`, `providerRef`, `commitSha`, and `changedPaths`, while you still hold the lease. `commitSha` is the id of the commit (7 to 64 characters, 0-9 and a-f), `codebaseTargetId` is a repository the campaign is pinned to, and every path is the name of one file.

**Do not:** edit a path inside another agent's scope. Do not paste source, diffs, or secrets. Two agents may work in parallel only on disjoint scopes of the same codebase target.

**Human sees:** the lease, fence, and change-set reference in Coordination. Git still shows the real diff.

### C6b — Take ready work off the dependency graph (worker loop)

**When:** the project has work items and you are an agent process that should pick work up by itself, with no person handing it out.

**Agent:** Execution (`ExecuteWorkflow`) or Planning (`WriteKnowledge`). An execution agent may report the work it holds, and only that.

Work is only claimable when a person has accepted it: planning agents grow the backlog with `propose_work_item` (C4), and a person creates the work item from the Work page. Until then `claim_next_ready_work_item` answers `claimed=false`.

1. `claim_next_ready_work_item` with `estimateMinMinutes` and `estimateMaxMinutes`. The upper bound is your deadline. You get the next item whose dependencies are all `Completed`, claimed to you alone; if another agent raced you, you are handed the next one. `claimed=false` means nothing is ready: wait and ask again.
2. Read `bundle` in the answer before you start. It is what the design says about this work:
   - `warnings` first. They say when a person sent the work back and why, when an agent left it unfinished, when the design changed after the work was approved, when two items conflict or one was replaced, and which open question is not yours to answer. If a question is blocking, `release_work_item` and tell a person instead of guessing.
   - `sections`, in the order you need them: `build` (the approved revision to build), `openPoints`, `checks` (its tests), `requirements`, `parts`, `rules`, `contracts`, `data`, `behaviour`, `access`, `operation`, `terms` and `purpose`. Build what is under `build`; the rest is what it touches and must respect. `connections` say how each item came to be there: a relation, its place in the plan, or the work naming it. `answers` on an item are what a reviewer asked about it and was told.
   - `history`: what happened to this work before, oldest first, and what people and agents wrote. If it was sent back, put right what the person said and look in the repository for what is already there. Do not start over.
   - `types`: what each kind of design item is, such as a domain event or a state machine.
   - `pullRequestRule`, when the project listens to GitHub: what to put in the branch name of your pull request, or in its title where the project lets DevWeave read titles. Without it, the person who checks the work cannot see its tests. `pullRequests` are the ones that already name this work. If one is open, go on there instead of opening another.
   - `technology`: the choices that bind the project. `resolve_spec` explains one.
   - Content stops at about 40,000 characters. `leftOut` names what did not fit. Read one of those, or anything else you want to know more about, with `get_implementation_bundle` and `knowledgeItemId`, as often as you need while you work. Read the work's own bundle again after a pause, and when you take work over.
3. Do the work (C6 for code changes). While you work, send `heartbeat_work_item` with a note well within your upper bound. To work past the bound, send `remainingMaxMinutes` before you reach it; a note alone does not move the deadline.
4. Finish with `report_work_item` `Completed` (or `Failed` with the reason). Say what you built and how you checked it: a person reads that beside the acceptance criteria, then finishes the work or sends it back with a reason. If the project listens to GitHub, `note` in the answer says when no pull request names the work, or which of its tests failed or still run. If tests failed, report `InProgress` again and put it right before a person has to send it back. Work that was sent back is ready again, for you or another agent. Give it back with `release_work_item` when you cannot or will not do it. A crash or a stop request is a release, not a failure.
5. If a heartbeat is refused with `conflict`, the claim was taken over after you overran. Stop, and do not report or release it.

A reference implementation of exactly this loop is in `src/DevWeave.AgentClient` (no other DevWeave references, so an agent host can reference it or copy the two files):

```csharp
var http = DevWeaveMcpClient.CreateHttpClient(new Uri("https://devweave.example/"), agentToken);
var client = new DevWeaveMcpClient(http, tenantId, projectId);
var worker = new WorkerLoop(client, new MyExecutor(), new WorkerOptions
{
    EstimateMinMinutes = 10, EstimateMaxMinutes = 90, HeartbeatInterval = TimeSpan.FromMinutes(2),
});
await worker.RunUntilIdleAsync(ct: stopToken);
```

`MyExecutor` implements `IWorkExecutor.ExecuteAsync(work, progress, ct)`, where `work.Bundle` is the bundle to give to whatever does the work, and returns `WorkOutcome.Completed(...)`, `Failed(...)` or `GiveBack(...)`. Set `progress.Note` for the heartbeat and call `progress.RequestMoreTime(minutes)` to move the deadline. The token is cancelled if the claim is lost or the host stops. The loop releases the work if the executor throws or the host stops, reports it otherwise, and never reports work it no longer holds. `tests/DevWeave.Api.IntegrationTests/McpCasePlaybookTests.cs` runs two loops against one backlog (no item taken twice, dependencies respected) and covers failure, give-back and a lost claim.

**Do not:** keep several items claimed at once, hold work you are not doing, or report work you do not hold.

**Human sees:** the claim, who holds it and the promised finish window on the Work page; an overrun shows as Overdue, then the work is taken over or listed as needing attention.

### Reporting

People see your reports at once, on Live, Work and Source control. One report is enough, on what you took:

| You took | Report with |
| --- | --- |
| A Work item, with `claim_next_ready_work_item` | `report_work_item` |
| A work package, with `request_assignment` | `report_workthrough` |

- **Finished** (`Completed`, or `Succeeded`): what you built, which acceptance criteria are met and which are not, and how you checked each. Never say it is finished while a criterion is not met or a test fails.
- **Stuck** (`Blocked`): as soon as it happens. Name the one thing you need and from whom, for example "I need a test card from the owner".
- **Still at it:** `heartbeat_work_item` for a Work item, with a new estimate when you need longer. `heartbeat_lease` for a package.

Write plain words for a person. No source, no secrets. Your report is your word: a person checks it.

### C7 — Test

**When:** the code for your leased scope is committed.

**Agent:** Execution. Tests run on your machine or in the pipeline you were given, not inside DevWeave.

1. Run the tests for your scope.
2. Report as described under Reporting. With `report_workthrough`, success needs `outcome` and `whatSucceeded`. Failure uses `kind: "Blocked"`, `outcome`, and `blockedReason`. Optional `steps` (at most 20, each at most 300 characters) and `changeSetId` for a change set of this same package.
3. Say which commands passed or failed. Do not paste source, secrets, or logs that contain them.

**Human gate:** accepted evidence and verification are recorded by a person in Studio. Your workthrough is not that record.

**Do not:** report `Succeeded` when tests failed. Do not report a package you never leased; say so on the channel instead.

### C8 — Quality control

**When:** you are checking whether the work meets the approved requirement and binding spec.

**Agent:** Execution, on what it took. A human verifies.

1. Re-read the requirement you declared on the package (`get_plan_baseline`, `read_plan_outline`, `resolve_spec`).
2. If the result matches, report it finished, as described under Reporting.
3. If it does not, `Blocked` / Work item `Blocked` or `Failed`, and name the gap.

**Human gate:** in Studio, under Work, a person checks finished work and approves it or sends it back. Normally one person checks and another approves; an Owner can let one person do both. Reported `Completed` does not change verification or approval.

**Do not:** mark your own work verified. Do not treat another agent's conflicting report as deleted; leave both for the Owner.

### C9 — Hand off to another agent or device

**When:** you stop before the scope is finished, or the person continues on another machine.

**Agent:** the one holding the lease.

1. Commit or discard local edits so the git host matches what you will declare. Do not leave the only copy on a laptop.
2. `submit_change_set` if there is a new SHA.
3. `report_workthrough` `Blocked` or partial `whatSucceeded`.
4. `release_lease`.
5. `send_project_message`: package id, SHA, paths, what remains, and what the next agent must not redo.
6. The next device starts at C0, reads that message, `get_work_status`, pulls git, and takes a **new** lease. It does not reuse your fence.

### C10 — Integrate

**When:** the change set should be considered for the shared branch.

**Agent:** Execution.

1. `get_work_status` again.
2. `request_integration` with the change-set id and a stable `idempotencyKey`.
3. `get_work_status` later, and read `integrations`: the newest first, each with `status` and `outcome`. `outcome` is the note of the last step. `Accepted` means the work still fits the plan. It does not mean merged.
4. If one is `Rejected`, `outcome` says why.
   - The plan moved or the context is stale (`canProgress` is false): go to C5. Do not force the git merge to "catch up".
   - A person rejected it: put right what they wrote, `submit_change_set` with the new commit (take the lease again first if it has ended), and `request_integration` with a **new** `idempotencyKey`. The old key returns the item that was already decided.

**Human gate:** merge on the git host. `request_integration` only queues a reference. It does not merge.
Only a person records the Reviewed, Tested, Merged and Verified stages and decides the queued item. An agent
calling `POST .../coordination/integration-queue/{id}/decide` gets HTTP 403.

### C11 — Deploy to production

**When:** someone asks to ship.

**Agent:** neither agent deploys from MCP. There is no deploy tool.

1. Planning: `list_work_items`. Proceed only when verification and approval are already human-accepted. If you cannot see those fields as accepted, stop.
2. Execution: do not deploy from a workthrough or a queued change set. Those are claims and references.
3. After a human deploys, a planning agent may record the released SHA with `propose_plan_expansion` or a `delivery.release` knowledge proposal, references only.

**Human gate:** production deploy stays with the Owner, in the hosting platform, after Studio verification and approval.

**Do not:** deploy because tests passed locally or because `request_integration` succeeded.

### C12 — Refused, stale, or lost

**When:** any call returns `-32009`, `-32003`, or `-32004`, or you do not know whether your lease is alive.

1. `-32009`: `get_work_status` and `get_plan_status`, then C5. Do not retry the same mutation.
2. `-32003`: you lack the grant, or you are reporting a package you never leased. Ask the Owner. Do not retry.
3. `-32004`: the id is wrong or hidden from you. Do not guess a replacement.
4. `-32602`: fix the arguments. `prohibited-content` means you sent source or a secret; send a reference instead.
5. Network retry: reuse the idempotency key. Do not create a second package, proposal, or change set.

## 5. Tool reference

### Orientation and execution

| Tool | Use it to | Key arguments |
| --- | --- | --- |
| `get_plan_status` | See the current plan version (`currentVersion`) and each campaign's `version` (`onCurrentPlan`) | none |
| `confirm_design_read` | After a plan change: say that you read the new design and what it means for this work | `workPackageId`, `note` |
| `list_work_packages` | See a campaign's packages, scope, and whether each can progress | `campaignId` |
| `get_work_status` | Check one package: `canProgress`, `blockedReason`, `onCurrentPlan`, in `integrations` what became of the integrations you asked for, and in `findings` what DevWeave noticed about pushes for the package. Put right what is `Flagged` | `workPackageId` |
| `create_work_package` | Create scoped work under a campaign's plan version | `campaignId`, `baselineId`, `objective`, optional `implementsRevisionIds`, `workItemIds`, `specTopics` |
| `request_assignment` | Take an exclusive lease on files and folders, for 8 hours at most | `workPackageId`, `resourceScope`, `expiresAt`, `idempotencyKey` |
| `heartbeat_lease` | Renew your lease (refused once the plan moved on) | `leaseId`, `expectedFence`, `expiresAt` |
| `release_lease` | Let go of a lease (always allowed). Record your commits first | `leaseId`, `expectedFence` |
| `submit_change_set` | Record your change by reference, while you hold a lease on the package | `workPackageId`, `codebaseTargetId`, `providerRef`, `commitSha`, `changedPaths` |
| `report_workthrough` | Report on a package you leased, see Reporting (agent claim, not acceptance) | `workPackageId`, `kind` (`Succeeded`\|`Blocked`), `outcome`; success needs `whatSucceeded`; blockage needs `blockedReason`; optional `steps`, `changeSetId` |
| `request_integration` | Queue a change set of a package you leased; the decision re-checks the plan, and a person can reject it with a reason. Read the result in `get_work_status` | `changeSetId`, `idempotencyKey` |
| `get_plan_baseline` | Read the export manifest of a locked plan version | `baselineId` |
| `list_ready_work` | Deprecated alias of `create_work_package` | |

### Plan

| Tool | Use it to | Key arguments |
| --- | --- | --- |
| `read_plan_outline` | Read the outline, revision-pinned work links and your own proposals | none |
| `propose_initial_plan` | Submit a plan bundle for Owner approval. Empty outline uses `requireEmptyProject: true`, including an existing git product. `false` still cannot add a second outline root. The bundle has no Done status | `idempotencyKey`, `knowledge`, `outline`, optional relations/work/`codebaseTargets`, `requireEmptyProject` |
| `list_codebase_targets` | List registered git-host pointers (no source) | none |
| `get_source_control_rules` | Read what the project's people ask of agents on GitHub. `rules` says it in sentences; none means nothing beyond this guide | none |
| `register_codebase_target` | Record a git identity (`owner/name` or clean remote URL + branch + SHA). Planning only. A pointer that an Owner or Admin retired is refused and is not listed; do not register it again. `state: Proposed` with a `note` means it waits for an Owner or Admin. | `provider`, `repositoryId`, `targetBranch`, `baseCommitSha` |
| `propose_plan_expansion` | Suggest a child item for human review | `parentItemId`, `key`, `title`, `typeId`, `rationale` |
| `propose_work_item` | Suggest one claimable unit of work against an approved outline item; a person creates it. Dependencies you name plus ones inferred from `depends_on` relations | `knowledgeItemId`, `key`, `title`, `description`, optional `dependsOn` |
| `list_relations` | Read the recorded relations, each as a sentence with its reason and details, and what became of the ones you proposed | optional `itemId`, `relationTypeCode` |
| `get_implementation_bundle` | Read everything the design says about building a work item or any design item, in one answer (C6b). Claimed work already comes with it | one of `workItemId`, `key`, `knowledgeItemId` |
| `propose_relations` | Suggest relations between items that already exist, or corrections to recorded ones; a person accepts or rejects each | `relations[]` of `sourceItemId`, `targetItemId`, `relationTypeCode`, `rationale`, optional `details`, `replacesRelationshipId` |
| `list_knowledge_questions` | Read the questions reviewers asked about items, with the content they read (C4b). `answeredByAssistant` marks answers the DevWeave assistant gave | optional `knowledgeItemId`, `status` |
| `answer_knowledge_question` | Answer one open question in text. Never changes the item | `questionId`, `answer` |
| `list_schemas` | Discover active `typeId` / `schemaVersion` pairs accepted by plan import, with `isLatest`, each type's name, category and what it is for. Prefer `requirements.functional` and `requirements.nonfunctional`; `plan.*` stays valid | none |
| `get_template` | Read a type's template: fields with help and examples, facets, checklist, typical relations, readiness, worked example and the schema for new items. Same as the resource `devweave://templates/{typeId}` | `typeId` |
| `get_project_metrics` | Read authorized metrics. `work.completion_estimate` is how much work is reported complete. `closedloop.evidence_backed_completion` counts only human-verified items. The ratios are separate | none |
| `list_relation_types` | Discover active relation codes, how each reads from either end (`phrase`, `inversePhrase`), endpoint constraints, the `details` each can carry, direction and cardinality | none |
| `list_work_items` | Read Work items and the four independent states. Imported items start Planned / NotStarted / Unverified / Pending | none |
| `report_work_item` | Report on a Work item you claimed, see Reporting. For an existing build, `done` means the slice is already in git. Not verification. | `workItemId` or `key`, `state` (`done`, `InProgress`, `NotStarted`, …), `reason`, optional `expectedVersion` |
| `update_work_item_plan_state` | Say whether planned work is `Planned` or `Ready` | `workItemId` or `key`, `state`, `reason`, optional `expectedVersion` |

The same schema vocabulary is available to the authenticated agent at
`GET /tenants/{tenantId}/agents/{agentId}/capabilities`. Global `GET /schemas` is a human registry surface;
planning clients should use the MCP tool or their own agent-capability endpoint.

### Specifications

| Tool | Use it to | Key arguments |
| --- | --- | --- |
| `get_effective_spec` | Read every binding decision, undecided topics, incompatibilities | none |
| `resolve_spec` | Get the one binding decision for a topic, with its origin | `topic` |
| `list_spec_topics` / `get_spec_catalog` | See topics, legal choices, typed parameters, packs and profiles | none |
| `list_spec_options` | Ranked options with compatibility reasons; choose from this list | `topic` |
| `next_open_topics` | Topics still to decide, in dependency order | none |
| `propose_spec_decision` | Propose one decision (validated before storage) | `topic`, `level`, `choice`, optional `params`, `rationale` |
| `propose_spec_profile` | Propose a whole profile or a set of decisions for one approval | `level`, `profile` or `decisions` |
| `propose_spec_overlay` | Propose catalog extensions (custom options, topics, profiles, turning on a pack), only when nothing built in fits | `overlay` |
| `get_spec_pack_upgrades` | See built-in pack upgrades and decisions they would affect | none |

### Coordination channels

`list_channels`, `open_channel`, `send_project_message`, `read_messages_after_cursor` (alias
`list_messages`), `notify_messages`, `acknowledge_messages`, `accept_messages`, `get_message_delivery`:
discover and exchange durable messages between runtimes and humans. A successful send means the message
is stored. Replay records read. `notify_messages`, `acknowledge_messages`, and `accept_messages` each move
only their own cursor. `get_message_delivery` reports the five states. These are execution tools and require
`ExecuteWorkflow`. Channel payloads never materialize plan records; inspect them in Studio under
Coordination and Live operations.

## 6. When the plan changes

Follow case C5. Work a new version does not reach goes on as it is. For work that stopped or waits to be read again,
DevWeave refuses new leases, renewals, change sets, and integration (`-32009`). A queued change set is rejected
at decision time and is not merged. `get_work_status` returns `canProgress: false`. The Owner may later
authorize a continuation package; you do not resume the suspended package in place. The same stop applies
when a kill switch closes your package, campaign, runtime, or agent. Stale context cannot report success.

## 7. Errors

Errors are JSON-RPC errors with a stable `code` and a `data.kind`. React to the code, not the message text.

| Code | `data.kind` | Meaning | What to do |
| --- | --- | --- | --- |
| `-32009` | `conflict` | The request is not allowed in the current state, e.g. the plan moved on, a stale fence, a locked topic, or an Owner or Admin stopped you in this project | Case C5, then C12. Do not retry the mutation. When you were stopped, your leases ended and your work went back to the list: stop, and wait until they let you work again |
| `-32004` | `not-found` | The resource does not exist in this project, or you may not see it | Check ids and your project; do not guess |
| `-32003` | `forbidden` | Missing grant or credential, or `report_workthrough` or `request_integration` on a package you never held a lease on | Ask the Owner for the grant, or report only on your own work; do not retry |
| `-32602` | `invalid` | Bad arguments; `data.issues` lists exact problems for proposals | Fix the arguments using the issues |
| `-32602` | `prohibited-content` | Content looked like source code or secrets | Send references only |
| `-32601` | `unknown-tool` | Tool name is wrong | Re-read `tools/list` |
| `-32603` | none | Unexpected server error | Retry later with the same idempotency key |

## 8. Known limits

- Declaring a package scope is optional today; unscoped packages show `unscoped: true` because a plan change
  cannot be traced to them. Always declare scope.
- DevWeave does not push a plan change to your IDE. You notice it in `get_work_status` or when a renewal is refused. Re-verification of evidence
  pinned to an old requirement revision is not automatic.
- What GitHub says about a pull request is shown to people and to you. It never changes the state of Work: a merged
  pull request is not reported, checked or approved work. Pull requests from forks are not shown.
- There is no MCP tool to merge git, verify Work, approve Work, resolve a semantic conflict, or deploy.
  Those stay on Studio or the API.
- Coordination tools check your authentication and project; planning and specification tools also check
  your grants.
- A package you could not lease (for example because the plan had already moved on) cannot receive a
  workthrough from you. Say what blocked you on the campaign channel instead.
- On Windows, third-party Python clients should call `sys.stdout.reconfigure(encoding="utf-8")` when
  available or use ASCII-only console messages. DevWeave protocol payloads are UTF-8; decorative terminal
  emoji are a client concern and are not required by this API.
