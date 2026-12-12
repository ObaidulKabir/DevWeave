export interface Project {
  id: string;
  name: string;
  key: string;
  description?: string | null;
  status?: string;
  updatedAt?: string | null;
  createdAt?: string;
  /** The person who checked a piece of work may approve it too. */
  soloApproval?: boolean;
  /** Whether the reader is an Owner or Admin of it. Absent when the server did not say. */
  mayManage?: boolean | null;
}

export interface KnowledgeItem {
  id: string;
  key: string;
  title: string;
  description?: string | null;
  state: string;
  reviewState: string;
  verificationState: string;
  currencyState?: string;
  typeId: string;
  schemaVersion: string;
  currentRevisionId?: string | null;
  currentRevisionNumber: number;
  createdAt?: string;
  createdBy?: string;
}

export interface KnowledgeRevision {
  id: string;
  knowledgeItemId?: string;
  revisionNumber: number;
  schemaVersion: string;
  content: string;
  reason: string;
  recordedAt: string;
  actor?: string;
  sourceReference?: string | null;
}

export interface ReviewDecision {
  reviewerId: string;
  decision: 'Approved' | 'Rejected';
  revisionId: string;
  revisionNumber: number;
  comment?: string | null;
  decidedAt: string;
}

export interface PlanLockItem {
  itemId: string;
  key: string;
  title: string;
  typeId: string;
  revisionId: string;
  revisionNumber: number;
  parentKey?: string | null;
}

export interface PlanDrift {
  hasDrift: boolean;
  lastBaselineId?: string | null;
  lastPlanVersion?: number | null;
  addedKeys: string[];
  removedKeys: string[];
  changedKeys: string[];
  staleWorkLinkKeys: string[];
  activeCampaignIdsOnPriorBaselines: string[];
}

export interface PlanLockPreview {
  canLock: boolean;
  items: PlanLockItem[];
  blockers: { key: string; reason: string }[];
  currentPlanVersion: number;
  nextPlanVersion: number;
  /** The version as people read it, for example 1.2. Null before the first lock. */
  currentVersion?: string | null;
  /** Which kind of version fits the change, and what each kind does to running work. Null while the plan cannot be locked. */
  advice?: PlanVersionAdvice | null;
  drift: PlanDrift;
}

export type PlanVersionKind = 'Minor' | 'Major';

/** What a new plan version does to one piece of work that is going on. */
export interface WorkEffect {
  workPackageId: string;
  objective: string;
  effect: 'GoesOn' | 'GoesOnAndChecks' | 'ReadsAgain' | 'Stops' | string;
  why: string;
}

export interface PlanVersionAdvice {
  suggested: PlanVersionKind;
  why: string;
  choices: { kind: PlanVersionKind; version: string; effects: WorkEffect[] }[];
}

/** Work that has not started and is not part of the locked plan. */
export interface WorkOutsidePlan {
  id: string;
  key: string;
  title: string;
  reason: 'NoLockedPlan' | 'NamesNoRequirement' | 'NotInLockedPlan' | string;
}

/** How the work of one application that has not started fits its locked plan. Version 0 means that none is locked. */
export interface PlanCoverage {
  projectId: string;
  planVersion: number;
  version?: string | null;
  waiting: number;
  outside: WorkOutsidePlan[];
}

export interface PlanBaselineSummary {
  id: string;
  goal: string;
  planVersion: number;
  version?: string;
  revisionCount: number;
  createdAt: string;
}

export interface PlanOutlineNode {
  itemId: string;
  rootItemId: string;
  parentItemId: string | null;
  position: number;
}

export interface PlanWorkLink {
  id: string;
  workItemId: string;
  knowledgeItemId: string;
  revisionId: string;
}

export interface PlanExpansionProposal {
  id: string;
  parentItemId: string;
  key: string;
  title: string;
  typeId: string;
  rationale: string;
  proposedBy: string;
  status: string;
  resolvedItemId: string | null;
  /** Why the reviewer accepted or rejected the proposal, when they said. */
  decisionNote?: string | null;
}

/** One thing that looks weak in a plan's breakdown. Advisory: it never blocks a proposal. */
export interface PlanBreakdownWarning {
  code: string;
  message: string;
  refs: string[];
}

export interface PlanBreakdownMetrics {
  knowledgeItems: number;
  requirements: number;
  requirementsCovered: number;
  workItems: number;
  dependencyEdges: number;
  readyAtStart: number;
  longestChain: number;
  maxParallel: number;
}

/** How a plan proposal breaks requirements into interdependent work. Levels are each work ref's depth (0 = no dependencies). */
export interface PlanBreakdown {
  metrics: PlanBreakdownMetrics;
  levels: Record<string, number>;
  criticalPath: string[];
  warnings: PlanBreakdownWarning[];
}

export interface PlanImportProposalSummary {
  id: string;
  idempotencyKey: string;
  payloadHash: string;
  requireEmptyProject: boolean;
  status: string;
  proposedBy: string;
  proposedAt: string;
  reviewedBy?: string | null;
  reviewedAt?: string | null;
  decisionNote?: string | null;
  knowledgeCount: number;
  outlineCount: number;
  relationCount: number;
  milestoneCount: number;
  workItemCount: number;
  codebaseTargetCount?: number;
}

export interface CodebaseTarget {
  id: string;
  provider: string;
  repositoryId: string;
  targetBranch: string;
  baseCommitSha: string;
  canonicalRef: string;
  browseUrl?: string | null;
  createdAt: string;
  /** Accepted, Proposed while it waits for an Owner or Admin, or Retired by one. A campaign only starts from an accepted one. */
  state?: string;
  /** The one to start from when a repository has several. */
  isPrimary?: boolean;
  retiredAt?: string | null;
  /** The agent that added it, when DevWeave knows one did. */
  addedByAgent?: string | null;
  /** The project watches what agents add, and nobody said yet that this one is fine. */
  needsLook?: boolean;
}

/** One thing a project can ask of agents. With one mode only, the others are not built yet, and needs says what is missing. */
export interface AgentControl {
  control: string;
  name: string;
  says: string;
  mode: string;
  modes: string[];
  needs?: string | null;
}

export interface SourceControlRules {
  /** 0 when nobody ever set a rule. */
  version: number;
  controls: AgentControl[];
  history: { version: number; modes: Record<string, string>; changedBy: string; changedAt: string; reason: string }[];
}

/** A commit for a work package: one an agent reported, or one GitHub said was pushed. */
export interface ChangeSet {
  id: string;
  workPackageId: string;
  packageKey?: string | null;
  packageObjective?: string | null;
  campaignId?: string | null;
  workItemIds: string[];
  provider?: string | null;
  repositoryId?: string | null;
  targetBranch?: string | null;
  commitSha: string;
  commitUrl?: string | null;
  providerRef: string;
  pullRequestUrl?: string | null;
  changedPaths: string[];
  recordedAt: string;
  /** Agent, or GitHub when DevWeave recorded the push itself. */
  origin?: string;
  /** About an agent's report: Confirmed, NotSeen when GitHub should have told about it by now, or nothing when it was not compared. */
  onGitHub?: string | null;
}

/** A change set an agent asked to integrate. Outcome is the note of its last step. */
export interface IntegrationQueueItem {
  id: string;
  status: string;
  outcome?: string | null;
  createdAt: string;
  decidedAt?: string | null;
  changeSet?: ChangeSet | null;
  /** What GitHub says about the pull request with this commit. Null when it told about none. */
  onGitHub?: { number: number; url: string; state: 'Open' | 'Draft' | 'Merged' | 'Closed' | string; changedAt: string } | null;
}

/** An open pull request from the branch of a lease, and what DevWeave asks for before it is merged. */
export interface MergeReadiness {
  repository: string;
  number: number;
  url: string;
  branch: string;
  headSha: string;
  workPackageId: string;
  objective: string;
  draft: boolean;
  ready: boolean;
  asks: { ask: 'OnPlan' | 'Reported' | 'Accepted' | 'KeepsToRules' | string; met: boolean; says: string }[];
}

/** An entry of the workspace's integration registry. Only workspace Owners and Admins can read it. */
export interface IntegrationEntry {
  id: string;
  provider: string;
  scope: string;
  credentialReference?: string | null;
  status: string;
  allowedMetadataFields: string[];
}

export interface ProjectReference {
  id: string;
  type: string;
  externalId: string;
  url?: string | null;
}

export interface PlanOutline {
  nodes: PlanOutlineNode[];
  links: PlanWorkLink[];
  proposals: PlanExpansionProposal[];
}

export interface Relationship {
  id: string;
  sourceItemId: string;
  targetItemId: string;
  relationTypeCode: string;
  status: string;
  createdAt?: string;
  createdBy?: string;
  /** Why it is true, in the words of whoever recorded it. */
  rationale?: string | null;
  /** What the relation adds to its two ends, by the names the relation type lists in `details`. */
  details?: Record<string, unknown> | null;
}

/**
 * Who is working on an item and whether the claim is healthy. Held is on track; Overdue is past the deadline the
 * agent promised; Stale means another agent may take it over; NeedsAttention means a person must decide.
 */
export interface WorkClaim {
  state: 'None' | 'Held' | 'Overdue' | 'Stale' | 'NeedsAttention';
  holderId?: string | null;
  idleMinutes?: number | null;
  overdueMinutes?: number | null;
  expectedFinishFrom?: string | null;
  expectedFinishBy?: string | null;
  reclaimCount: number;
}

export interface WorkItem {
  id: string;
  key: string;
  title: string;
  description?: string;
  milestoneId?: string | null;
  dependsOn?: string[];
  plannedState: string;
  reportedState: string;
  verificationState: string;
  approvalState: string;
  version?: number;
  updatedAt?: string;
  claim?: WorkClaim;
  priority?: string;
  /** Who reported it last, who checked it, and who approved or refused it. */
  reportedBy?: string | null;
  verifiedBy?: string | null;
  approvedBy?: string | null;
  /** What GitHub says about it, the one that matters most first. */
  pullRequests?: PullRequest[];
}

/** A pull request that names a piece of work, with the tests of its newest commit. */
export interface PullRequest {
  repository: string;
  number: number;
  title: string;
  url: string;
  branch: string;
  state: 'Open' | 'Draft' | 'Merged' | 'Closed';
  tests: 'None' | 'Running' | 'Passed' | 'Failed';
  failed: { name: string; url?: string | null }[];
  updatedAt: string;
}

/** A GitHub repository that writes to a project. Path is where, after the server's own address. */
export interface ConnectedRepository {
  id: string;
  repository: string;
  path: string;
  connectedAt: string;
  lastHeardAt?: string | null;
  /** Whether DevWeave may keep pull request titles and find work by them. Off unless an Owner or Admin allows it. */
  pullRequestTitles?: boolean;
  /** Whether DevWeave may keep the names of the files a push changed. Off unless an Owner or Admin allows it. */
  changedPaths?: boolean;
  /** When GitHub last told about a push. Without one, the webhook probably does not send pushes. */
  lastPushAt?: string | null;
}

/** Something DevWeave noticed about a push while a rule was on. */
export interface SourceControlFinding {
  id: string;
  control: string;
  controlName: string;
  mode: string;
  /** Flagged, Unknown when DevWeave could not tell, or Blocked. */
  outcome: string;
  says: string;
  repository: string;
  branch: string;
  commitSha: string;
  commitUrl: string;
  workPackageId?: string | null;
  packageKey?: string | null;
  /** Who holds or held the lease. It may have been somebody else who pushed. */
  agentId?: string | null;
  seenAt: string;
}

export interface Milestone {
  id: string;
  key: string;
  title: string;
  state: string;
  dueAt?: string | null;
  version?: number;
}

export interface ActivityPin {
  itemId: string;
  revisionId: string;
  position: number;
}

export interface Activity {
  id: string;
  type: string;
  purpose: string;
  status: string;
  startedAt: string;
  actor?: string;
  reason?: string | null;
  inputs?: ActivityPin[];
  outputs?: ActivityPin[];
}

export interface AgentExecutionProvenance {
  provider: string;
  model: string;
  modelVersion?: string | null;
  configurationFingerprint?: string | null;
  toolFingerprint?: string | null;
  externalRunReference?: string | null;
}

export interface ActivityProvenance {
  activityId: string;
  activityType: string;
  used: { itemId: string; revisionId: string }[];
  generated: { itemId: string; revisionId: string }[];
  agentExecution?: AgentExecutionProvenance | null;
}

export interface EvidenceItem {
  id: string;
  type: string;
  relatedCriterion: string;
  criterionItemId?: string | null;
  criterionRevisionId?: string | null;
  reviewState: string;
  recordedAt?: string;
  integrityHash?: string | null;
  /** What an agent says it checked (ADR-005). Older records have none. */
  testResult?: TestResult | null;
  /** GitHub's own result for the commit the test result names. Null when no repository is connected. */
  gitHub?: { state: 'Passed' | 'Failed' | 'Running' | 'NotReported'; failed: string[] } | null;
}

export interface TestResult {
  workItemId: string;
  criterionKey: string;
  succeeded: boolean;
  checked: string;
  happened: string;
  notChecked: string;
  passed: number;
  failed: number;
  skipped: number;
  commitSha?: string | null;
  runUrl?: string | null;
}

export interface Metric {
  key: string;
  value: number;
  unit: string;
  definitionVersion?: string;
  includedPopulation: string;
  excludedPopulation?: string;
  calculatedAt?: string;
  isEstimate?: boolean;
}

export interface Membership {
  id: string;
  principalId: string;
  role: string;
  status: string;
}

export interface AgentPrincipal {
  id: string;
  tenantId: string;
  email: string;
  type: string;
  isActive: boolean;
  alias?: string | null;
}

export interface AgentCredential {
  id: string;
  tenantId: string;
  agentId: string;
  label: string;
  status: string;
  createdAt: string;
  expiresAt?: string | null;
  revokedAt?: string | null;
}

/** Capability grant: Proposed until a human approves it; Revoked is terminal (AGT-013). */
export interface AgentGrant {
  id: string;
  tenantId: string;
  projectId?: string | null;
  agentId: string;
  capability: string;
  classificationCeiling: string;
  status: string;
  grantedAt: string;
  expiresAt?: string | null;
  approvedBy?: string | null;
  approvedAt?: string | null;
  revokedBy?: string | null;
  revokedAt?: string | null;
}

/**
 * Result of connecting an agent to a project in one step (POST /agents/connect): the agent, whether it was created,
 * the one-time key, the grants now in force, and the paths to exchange the key and call MCP.
 */
export interface AgentConnected {
  agent: AgentPrincipal;
  agentCreated: boolean;
  preset: string;
  credential: AgentCredentialIssued;
  grants: AgentGrant[];
  exchangePath: string;
  mcpPath: string;
}

/** Returned once when a credential is issued or rotated. */
export interface AgentCredentialIssued extends AgentCredential {
  plainTextSecret: string;
}

/** One stage of an owner-side key test (POST /agent-credentials/{id}/test). */
export interface KeyTestStage {
  name: string;
  status: 'passed' | 'failed' | 'skipped';
  detail: string;
}

export interface KeyTestResult {
  ok: boolean;
  agentId?: string | null;
  stages: KeyTestStage[];
}

export interface LifecycleProfile {
  id: string;
  tenantId: string;
  key: string;
  name: string;
  version: string;
  createdAt: string;
}

export interface WhoAmI {
  tenantId?: string;
  principalId?: string;
  principalType?: string;
}

/** One thing that happened in a project. `action` is the code it was recorded under; lib/history puts it in words. */
export interface HistoryEntry {
  id: string;
  at: string;
  actorId: string;
  actor: string;
  byAgent: boolean;
  action: string;
  subject?: string | null;
  detail?: string | null;
}

/** An agent an Owner or Admin stopped in a project. */
export interface AgentStop {
  id: string;
  agentId: string;
  reason: string;
  stoppedBy: string;
  stoppedAt: string;
}

export interface CampaignCodebasePin {
  codebaseTargetId: string;
  provider: string;
  repositoryId: string;
  targetBranch: string;
  baseCommitSha: string;
}

export interface Campaign {
  id: string;
  objective: string;
  executionMode: string;
  status: string;
  baselineId: string;
  createdAt: string;
  pins?: CampaignCodebasePin[];
}

export interface PlanStatusCampaign {
  id: string;
  baselineId: string;
  planVersion: number;
  version?: string | null;
  onCurrentPlan: boolean;
  status: string;
  objective: string;
}

export interface PlanStatus {
  currentPlanVersion: number;
  currentVersion?: string | null;
  currentBaselineId: string | null;
  lockedAt: string | null;
  campaigns: PlanStatusCampaign[];
  approvedRevisionDrift?: ApprovedRevisionDrift[];
}

export interface ApprovedRevisionDrift {
  itemId: string;
  key: string;
  lockedRevisionId: string;
  approvedRevisionId: string;
  instruction?: string;
}

export interface RebaseDecision {
  id: string;
  workPackageId: string;
  impactReportId: string;
  kind: string;
  reason: string;
  authorizedAt?: string;
  continuationWorkPackageId?: string | null;
  requiresContextRefresh: boolean;
}

export interface ImpactFinding {
  position: number;
  itemId: string;
  revisionId?: string | null;
  resourceKind: string;
  disposition: string;
  relationPath: string;
  rule: string;
}

export interface ImpactReport {
  id: string;
  analyzedAt: string;
  findings: ImpactFinding[];
}

export interface Workthrough {
  id: string;
  workPackageId: string;
  recordedBy: string;
  kind: 'Succeeded' | 'Blocked' | string;
  outcome: string;
  whatSucceeded: string;
  blockedReason: string | null;
  steps: string[];
  changeSetId: string | null;
  recordedAt: string;
}

export interface WorkPackageStatus {
  id: string;
  campaignId: string;
  baselineId: string;
  planVersion: number;
  version?: string | null;
  /** Something the work depends on changed, so its agent was asked to check. */
  planNote?: string | null;
  onCurrentPlan: boolean;
  key: string;
  objective: string;
  status: string;
  canProgress: boolean;
  blockedReason: string | null;
  implementsRevisionIds: string[];
  workItemIds: string[];
  specTopics: string[];
  unscoped: boolean;
  latestWorkthrough?: Workthrough | null;
  continuationWorkPackageId?: string | null;
  revisionDrift?: ApprovedRevisionDrift[];
}

export interface Runtime {
  id: string;
  principalId: string;
  runtimeClass: string;
  status: string;
  lastHeartbeatAt?: string | null;
  createdAt?: string;
}

/** Active exclusive hold on a work-package path scope. */
export interface Lease {
  id: string;
  workPackageId: string;
  runtimeId: string;
  resourceScope: string;
  fence: number;
  expiresAt: string;
  state: string;
  createdAt?: string;
}

export interface CoordinationChannel {
  id: string;
  campaignId?: string | null;
  workPackageId?: string | null;
  channelType: string;
  visibility: string;
  sequenceHighWatermark: number;
  createdAt: string;
}

export interface CoordinationMessage {
  id: string;
  channelId: string;
  sequence: number;
  senderId: string;
  runtimeId: string;
  messageType: string;
  schemaVersion: string;
  allowedMetadataJson?: string;
  payloadJson?: string;
  createdAt: string;
}

export interface McpDirectory {
  serviceRef: string;
  capabilities: string[];
}

export interface SearchHit {
  itemId: string;
  revisionId: string;
  title: string;
  typeId: string;
  lifecycle: string;
  review: string;
  verification: string;
  recordedAt: string;
}

/** One immutable version of a stored document. `classification` and `status` may arrive as names or numbers. */
export interface ArtifactVersion {
  id: string;
  key: string;
  version: number;
  mediaType: string;
  sizeInBytes: number;
  checksum: string;
  checksumAlgorithm: string;
  classification: string | number;
  creator: string;
  createdAt: string;
  status: string | number;
}

export interface ArtifactVerification {
  match: boolean;
  expectedChecksum: string;
  actualChecksum: string;
  checksumAlgorithm: string;
}

export interface ArtifactDownload {
  downloadUrl: string;
  expiresAt: string;
}

export type StudioView =
  | 'overview'
  | 'knowledge'
  | 'relations'
  | 'work'
  | 'activity'
  | 'evidence'
  | 'access'
  | 'settings'
  | 'coordination'
  | 'reports';

export interface SpecParameter {
  name: string;
  kind: 'string' | 'integer' | 'boolean';
  required: boolean;
  allowedValues: string[];
}

export interface SpecChoice {
  id: string;
  label: string;
  support: 'recommended' | 'supported' | 'discouraged' | 'deprecated';
  source: string;
  custom: boolean;
  parameters: SpecParameter[];
}

export interface SpecTopic {
  id: string;
  title: string;
  description: string;
  domain: string;
  allowCustom: boolean;
  default?: string | null;
  source: string;
  choices: SpecChoice[];
  constraintRules: string[];
  rules: { whenChoice: string; otherTopic: string; allowedOtherChoices: string[] }[];
}

export interface SpecDecisionView {
  topic: string;
  scope: 'platform' | 'tenant' | 'project';
  choice: string;
  params: Record<string, string>;
  constraints: { rule: string; value: string }[];
  locked: boolean;
  itemId?: string | null;
  revisionId?: string | null;
  revisionNumber?: number | null;
  definedAt: string;
}

export interface SpecResolutionView {
  topic: string;
  decided: boolean;
  origin?: 'predefined' | 'firstapproved' | 'override' | null;
  binding?: SpecDecisionView | null;
  conflicts: { reason: string; binding: SpecDecisionView; other: SpecDecisionView }[];
}

export interface SpecEffective {
  decisions: SpecResolutionView[];
  incompatibilities: { path: string; message: string }[];
  undecidedTopics: string[];
}

export interface SpecPackStatus {
  id: string;
  version: string;
  description: string;
  enabled: boolean;
  required: boolean;
  latestVersion: string;
  pinned: boolean;
  updateAvailable: boolean;
}

export interface SpecProfile {
  id: string;
  label: string;
  description: string;
  projectType: string;
  source: string;
  decisions: { topic: string; choice: string; params: Record<string, string> }[];
}

export interface SpecCatalog {
  packs: SpecPackStatus[];
  topics: SpecTopic[];
  profiles: SpecProfile[];
  problems: { source: string; issues: { path: string; message: string }[] }[];
}

export interface SpecUpgrade {
  pack: string;
  from: string;
  to: string;
  topicsAdded: string[];
  topicsRemoved: string[];
  choiceChanges: { topic: string; choice: string; change: string }[];
  defaultChanges: { topic: string; from?: string | null; to?: string | null }[];
  decisionChanges: { topic: string; fromChoice?: string | null; toChoice?: string | null; lockChanged: boolean }[];
  profilesAdded: string[];
  profilesRemoved: string[];
  affectedDecisions: string[];
}

/** A reviewer's question about one revision of an item, and the designing agent's answer. */
export interface KnowledgeQuestion {
  id: string;
  knowledgeItemId: string;
  revisionId: string;
  field?: string | null;
  text: string;
  askedBy: string;
  askedAt: string;
  status: 'Open' | 'Answered' | 'Withdrawn';
  answer?: string | null;
  answeredBy?: string | null;
  answeredAt?: string | null;
}
