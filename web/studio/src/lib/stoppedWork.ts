import { apiFetch } from './api';
import type { ImpactReport, PlanStatus, RebaseDecision, WorkPackageStatus } from './types';

export interface StoppedWork {
  report: ImpactReport | null;
  decisions: RebaseDecision[];
  /** Work a newer plan stopped, with what was decided about it last. Dropped and continued work is not in it. */
  packages: { work: WorkPackageStatus; decision: RebaseDecision | null }[];
}

const NOTHING: StoppedWork = { report: null, decisions: [], packages: [] };
const OPEN = new Set(['Proposed', 'Available', 'Leased', 'Submitted']);
const asArray = <T,>(value: T[] | null | undefined): T[] => (Array.isArray(value) ? value : []);

/** `base` is the address of the project. Plan versions shows this, and the Overview counts what nobody decided about yet. */
export async function loadStoppedWork(base: string): Promise<StoppedWork> {
  const reports = asArray(await apiFetch<ImpactReport[]>(`${base}/impact-reports`));
  const report = reports.slice().sort((left, right) => right.analyzedAt.localeCompare(left.analyzedAt))[0];
  if (!report) return NOTHING;

  const [decisionList, status] = await Promise.all([
    apiFetch<RebaseDecision[]>(`${base}/impact-reports/${report.id}/rebase-decisions`),
    apiFetch<PlanStatus>(`${base}/coordination/plan-status`),
  ]);
  const decisions = asArray(decisionList);
  // Some work of a campaign can go on under a newer plan while the rest of it waits for a decision. A campaign somebody stopped by
  // hand can simply be started again.
  const replaced = asArray(status.campaigns).filter((campaign) => campaign.baselineId !== status.currentBaselineId && ['Active', 'Suspended', 'Proposed'].includes(campaign.status));
  const packages = (await Promise.all(replaced.map((campaign) =>
    apiFetch<WorkPackageStatus[]>(`${base}/coordination/campaigns/${campaign.id}/packages`).then(asArray).catch(() => [])))).flat();
  return {
    report,
    decisions,
    packages: packages.filter((work) => OPEN.has(work.status) && !work.onCurrentPlan).map((work) => ({ work, decision: latest(decisions, work.id) })),
  };
}

function latest(decisions: RebaseDecision[], workPackageId: string): RebaseDecision | null {
  return decisions
    .filter((decision) => decision.workPackageId === workPackageId)
    .sort((left, right) => (right.authorizedAt ?? '').localeCompare(left.authorizedAt ?? ''))[0] ?? null;
}
