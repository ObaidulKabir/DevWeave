import { createContext, ReactNode, useCallback, useContext, useEffect, useMemo, useRef, useState } from 'react';
import { useLocation } from 'react-router-dom';
import { useWorkspace } from '../workspace/WorkspaceContext';
import { ApiError, apiFetch } from './api';
import type { AreaId } from './areas';
import { isDecided, withoutDoubles, workRows } from './sourceControl';
import { loadStoppedWork } from './stoppedWork';
import type {
  AgentGrant, AgentPrincipal, Campaign, ChangeSet, CodebaseTarget, EvidenceItem, IntegrationQueueItem, KnowledgeItem, MergeReadiness, SourceControlFinding, WorkItem, WorkPackageStatus,
} from './types';
import { PLAN_IMPORTS_CHANGED } from './usePendingPlanImports';
import { withoutWork, workFlow } from './workFlow';

/**
 * Every decision that waits for an Owner or Admin, read once for the whole app. The menu, Today and the pages of the areas show the
 * same list, so they can never count differently.
 */

/** One thing somebody has to decide about, by name. */
export interface WaitingThing {
  id: string;
  title: string;
  /** Why it waits, when that is known. */
  detail?: string | null;
  to: string;
  /** A page elsewhere, such as the pull request on GitHub, where the next step is taken. */
  away?: { url: string; text: string };
  /** A request to integrate, which can be decided right where it is listed. */
  integration?: IntegrationQueueItem;
}

export interface WaitingGroup {
  key: string;
  area: AreaId;
  count: number;
  label: string;
  /** Why it waits. It says what is needed, not who does it, because it is shown to everybody. */
  hint: string;
  to: string;
  action: string;
  /** Empty when only the number is known. */
  things: WaitingThing[];
}

export interface Waiting {
  groups: WaitingGroup[];
  total: number;
  /** False until it was read for the first time. Nothing is claimed before that. */
  known: boolean;
  /** True when a part could not be read, so there may be more. */
  incomplete: boolean;
  reload: () => Promise<void>;
}

/** What has to be asked for. The rest the workspace knows already. */
export interface WaitingFacts {
  packages: WorkPackageStatus[];
  changeSets: ChangeSet[];
  queue: IntegrationQueueItem[];
  merges: MergeReadiness[];
  findings: SourceControlFinding[];
  stopped: { id: string; objective: string }[];
  repositories: CodebaseTarget[];
  planProposals: number;
  expansions: { id: string; key: string; title?: string }[];
  workProposals: { id: string; key?: string; title?: string }[];
  relationProposals: number;
  grants: number;
}

const POLL_MS = 60_000;
/** Coming back to a page soon after the last time asks nothing new. */
const FRESH_MS = 5_000;
const count = (n: number, one: string, many: string) => `${n} ${n === 1 ? one : many}`;

export function waitingGroups(facts: WaitingFacts, known: { knowledge: KnowledgeItem[]; workItems: WorkItem[]; evidence: EvidenceItem[] }): WaitingGroup[] {
  const { knowledge, workItems, evidence } = known;
  const rows = workRows(facts.packages, withoutDoubles(facts.changeSets), workItems, new Set(facts.merges.map((pull) => pull.workPackageId)));
  const flows = rows.map((row) => workFlow(row, facts.queue, facts.merges, facts.findings, workItems)).filter((flow) => flow.group === 'you');
  const loose = withoutWork(rows, facts.queue, []).queue.filter((item) => !isDecided(item.status));
  const named = new Set(flows.flatMap((flow) => [flow.row.packageId ?? '', ...flow.row.itemIds]));

  const work = (item: WorkItem): WaitingThing => ({ id: item.id, title: `${item.key} ${item.title}`, to: `/work?item=${item.id}` });
  // The draft of an expansion is decided together with it, so it is not counted a second time.
  const expanding = new Set(facts.expansions.map((proposal) => proposal.key));
  const proposed = knowledge.filter((item) => item.state === 'Proposed' && !expanding.has(item.key));
  const design = (item: KnowledgeItem): WaitingThing => ({ id: item.id, title: `${item.key} ${item.title}`, to: `/knowledge?item=${item.id}` });

  const groups: (Omit<WaitingGroup, 'count' | 'label'> & { count?: number; one: string; many: string })[] = [
    {
      key: 'stuck', area: 'monitor', one: 'piece of work is stuck', many: 'pieces of work are stuck', hint: 'Its agent wrote what is missing. Nothing more happens until somebody helps.', to: '/work', action: 'Help it on',
      things: workItems.filter((item) => ['Blocked', 'Failed'].includes(item.reportedState) && !named.has(item.id)).map(work),
    },
    {
      key: 'merging', area: 'monitor', one: 'piece of work on its way to a merge', many: 'pieces of work on their way to a merge', hint: 'A person accepts it, or puts right what is in the way.', to: '/source-control#work', action: 'Open Source control',
      things: [
        ...flows.map((flow): WaitingThing => ({
          id: flow.row.id, title: flow.row.title, detail: flow.says, to: flow.row.packageId ? `/source-control#package-${flow.row.packageId}` : `/source-control#item-${flow.row.id}`,
          integration: flow.asks.find((item) => !isDecided(item.status)),
          away: pullToMerge(flow.merges),
        })),
        ...loose.map((item): WaitingThing => ({ id: item.id, title: 'A commit that belongs to no work', detail: 'Somebody asked to integrate it.', to: '/source-control#noticed', integration: item })),
      ],
    },
    {
      key: 'to-check', area: 'monitor', one: 'finished piece of work to check', many: 'finished pieces of work to check', hint: 'An agent says it is finished. Only a person checks and approves it.', to: '/work', action: 'Check the work',
      things: workItems.filter((item) => item.reportedState === 'Completed' && item.approvalState !== 'Approved').map(work),
    },
    {
      key: 'abandoned', area: 'monitor', one: 'piece of work nobody is moving', many: 'pieces of work nobody is moving', hint: 'The agent missed its own time, and no other agent takes it until somebody puts it back.', to: '/work', action: 'Look at it',
      things: workItems.filter((item) => item.claim?.state === 'NeedsAttention').map(work),
    },
    {
      key: 'stopped', area: 'design', one: 'piece of work the newest plan stopped', many: 'pieces of work the newest plan stopped', hint: 'Agents cannot go on with it until a person says what happens to it.', to: '/plan-versions', action: 'Decide',
      things: facts.stopped.filter((entry) => !named.has(entry.id)).map((entry) => ({ id: entry.id, title: entry.objective, to: '/plan-versions' })),
    },
    { key: 'plans', area: 'design', one: 'plan an agent proposed', many: 'plans agents proposed', hint: 'Nothing is created until it is approved.', to: '/plan-import', action: 'Read the plan', things: [], count: facts.planProposals },
    {
      key: 'expansions', area: 'design', one: 'addition to the plan', many: 'additions to the plan', hint: 'It stays a suggestion until it is accepted.', to: '/plan-outline', action: 'Look at additions',
      things: facts.expansions.map((entry) => ({ id: entry.id, title: [entry.key, entry.title].filter(Boolean).join(' '), to: '/plan-outline' })),
    },
    {
      key: 'work-proposals', area: 'design', one: 'piece of work an agent proposed', many: 'pieces of work agents proposed', hint: 'No agent can take it until it is accepted.', to: '/work', action: 'Look at proposals',
      things: facts.workProposals.map((entry) => ({ id: entry.id, title: [entry.key, entry.title].filter(Boolean).join(' '), to: '/work' })),
    },
    { key: 'relations', area: 'design', one: 'connection an agent proposed', many: 'connections agents proposed', hint: 'It is not part of the design until it is accepted.', to: '/knowledge#relations', action: 'Look at connections', things: [], count: facts.relationProposals },
    {
      key: 'decisions', area: 'design', one: 'specification to decide', many: 'specifications to decide', hint: 'It holds for agents only after a person approved it.', to: '/specifications', action: 'Decide',
      things: proposed.filter((item) => item.typeId === 'spec.decision').map((item) => ({ ...design(item), to: '/specifications' })),
    },
    {
      key: 'knowledge', area: 'design', one: 'design item to approve', many: 'design items to approve', hint: 'It stays out of the plan until a person approved it.', to: '/knowledge', action: 'Review them',
      things: proposed.filter((item) => item.typeId !== 'spec.decision').map(design),
    },
    { key: 'evidence', area: 'govern', one: 'piece of evidence to review', many: 'pieces of evidence to review', hint: 'It proves nothing until somebody looked at it.', to: '/evidence', action: 'Review evidence',
      // A test result is reviewed where the work is checked, so it leads there.
      things: evidence.filter((record) => record.reviewState === 'Unreviewed' && record.testResult).map((record) => ({ id: record.id, title: record.relatedCriterion, detail: record.testResult!.succeeded ? 'Tests passed' : 'Tests failed', to: `/work?item=${record.testResult!.workItemId}` })), count: evidence.filter((record) => record.reviewState === 'Unreviewed').length },
    { key: 'grants', area: 'govern', one: 'permission an agent asks for', many: 'permissions agents ask for', hint: 'It has no effect until it is approved.', to: '/agents', action: 'Decide', things: [], count: facts.grants },
    {
      key: 'repositories', area: 'setup', one: 'repository an agent added', many: 'repositories agents added', hint: 'No campaign starts from it until it is accepted.', to: '/source-control#repositories', action: 'Look at it',
      things: facts.repositories.map((entry) => ({ id: entry.id, title: entry.repositoryId, to: '/source-control#repositories' })),
    },
  ];
  return groups.map(({ one, many, ...group }) => {
    const total = group.count ?? group.things.length;
    return { ...group, count: total, label: count(total, one, many) };
  }).filter((group) => group.count > 0);
}

/** A pull request that has everything, which only somebody on GitHub merges. */
function pullToMerge(merges: MergeReadiness[]): WaitingThing['away'] {
  const ready = merges.find((pull) => pull.ready && !pull.draft);
  return ready ? { url: ready.url, text: `Open pull request #${ready.number} on GitHub` } : undefined;
}

const NOTHING: Waiting = { groups: [], total: 0, known: false, incomplete: false, reload: async () => undefined };
const WaitingContext = createContext<Waiting>(NOTHING);
export const useWaiting = () => useContext(WaitingContext);

export function WaitingProvider({ children }: { children: ReactNode }) {
  const { tenantId, project, live, knowledge, workItems, evidence, managesWorkspace, setWorkItems, setKnowledge, setEvidence } = useWorkspace();
  const { pathname } = useLocation();
  const projectId = project?.id;
  const [facts, setFacts] = useState<WaitingFacts | null>(null);
  const [incomplete, setIncomplete] = useState(false);
  /** Counts the times it was asked. An answer that another question has overtaken is thrown away. */
  const turn = useRef(0);
  const asked = useRef(0);
  const shown = useRef({ workItems, knowledge, evidence });
  shown.current = { workItems, knowledge, evidence };

  const load = useCallback(async () => {
    if (!live || !tenantId || !projectId) return;
    turn.current += 1;
    const mine = turn.current;
    asked.current = Date.now();
    const base = `/tenants/${tenantId}/projects/${projectId}`;
    let failed = false;
    const missed = (error: unknown) => {
      // What somebody may not read does not wait for them.
      if (!(error instanceof ApiError && (error.status === 403 || error.status === 404))) failed = true;
      return null;
    };
    const list = <T,>(path: string) => apiFetch<T[]>(path).catch(missed).then((rows) => (Array.isArray(rows) ? rows : []));
    const proposals = <T extends { status: string }>(path: string) => list<T>(path).then((rows) => rows.filter((row) => row.status === 'Proposed'));
    const before = shown.current;
    const [queue, targets, changeSets, merges, findings, stopped, plans, outline, work, relations, grants, packages, items, knowledgeNow, evidenceNow] = await Promise.all([
      list<IntegrationQueueItem>(`${base}/coordination/integration-queue`),
      list<CodebaseTarget>(`${base}/coordination/codebase-targets`),
      list<ChangeSet>(`${base}/coordination/change-sets`),
      list<MergeReadiness>(`${base}/source-control/merge-readiness`),
      list<SourceControlFinding>(`${base}/source-control/findings`),
      loadStoppedWork(base).catch(missed),
      proposals(`${base}/plan-import-proposals/`),
      apiFetch<{ proposals?: { id: string; key: string; title?: string; status: string }[] }>(`${base}/plan/`).catch(missed),
      proposals<{ id: string; key?: string; title?: string; status: string }>(`${base}/plan/work-proposals`),
      proposals(`${base}/plan/relation-proposals`),
      managesWorkspace ? proposedGrants(tenantId, list) : 0,
      list<Campaign>(`${base}/coordination/campaigns`).then((campaigns) => Promise.all(campaigns.map(({ id }) => list<WorkPackageStatus>(`${base}/coordination/campaigns/${id}/packages`)))),
      apiFetch<WorkItem[]>(`${base}/work-items`).catch(missed),
      apiFetch<KnowledgeItem[]>(`${base}/knowledge`).catch(missed),
      apiFetch<EvidenceItem[]>(`${base}/evidence`).catch(missed),
    ]);
    if (mine !== turn.current) return;
    // Not when somebody decided something in the meantime: the page was read again after that, and this answer is older. And not
    // when nothing changed, so that a page somebody is busy with stays as it is.
    const isNews = (next: unknown, old: unknown[], current: unknown[]) => Array.isArray(next) && old === current && JSON.stringify(next) !== JSON.stringify(old);
    if (isNews(items, before.workItems, shown.current.workItems)) setWorkItems(items!);
    if (isNews(knowledgeNow, before.knowledge, shown.current.knowledge)) setKnowledge(knowledgeNow!);
    if (isNews(evidenceNow, before.evidence, shown.current.evidence)) setEvidence(evidenceNow!);
    setIncomplete(failed);
    setFacts({
      queue, changeSets, merges, findings, packages: packages.flat(),
      repositories: targets.filter((target) => target.state === 'Proposed'),
      stopped: (stopped?.packages ?? []).filter((entry) => entry.decision === null).map(({ work: entry }) => ({ id: entry.id, objective: entry.objective })),
      planProposals: plans.length, expansions: (outline?.proposals ?? []).filter((proposal) => proposal.status === 'Proposed'), workProposals: work, relationProposals: relations.length, grants,
    });
  }, [live, tenantId, projectId, managesWorkspace, setWorkItems, setKnowledge, setEvidence]);

  useEffect(() => {
    setFacts(null);
    setIncomplete(false);
  }, [live, tenantId, projectId]);

  useEffect(() => {
    void load();
    // Nobody looks at a hidden page. What changed meanwhile is read when it is looked at again.
    const look = () => {
      if (!document.hidden) void load();
    };
    const timer = window.setInterval(look, POLL_MS);
    document.addEventListener('visibilitychange', look);
    window.addEventListener(PLAN_IMPORTS_CHANGED, look);
    return () => {
      turn.current += 1;
      window.clearInterval(timer);
      document.removeEventListener('visibilitychange', look);
      window.removeEventListener(PLAN_IMPORTS_CHANGED, look);
    };
  }, [load]);

  // Somebody who decided something on one page sees the new number on the next one.
  useEffect(() => {
    if (asked.current > 0 && Date.now() - asked.current > FRESH_MS) void load();
  }, [pathname, load]);

  const value = useMemo((): Waiting => {
    const groups = facts ? waitingGroups(facts, { knowledge, workItems, evidence }) : [];
    return { groups, total: groups.reduce((sum, group) => sum + group.count, 0), known: facts !== null, incomplete, reload: load };
  }, [facts, incomplete, knowledge, workItems, evidence, load]);
  return <WaitingContext.Provider value={value}>{children}</WaitingContext.Provider>;
}

/** Permissions that nobody approved yet. They belong to the workspace, not to one application. */
async function proposedGrants(tenantId: string, list: <T>(path: string) => Promise<T[]>): Promise<number> {
  const agents = await list<AgentPrincipal>(`/tenants/${tenantId}/agents`);
  const grants = await Promise.all(agents.map((agent) => list<AgentGrant>(`/tenants/${tenantId}/agents/${agent.id}/grants`)));
  return grants.flat().filter((grant) => grant.status === 'Proposed').length;
}
