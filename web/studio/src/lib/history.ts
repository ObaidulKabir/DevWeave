import type { HistoryEntry } from './types';
import { forPeople } from './workStatus';

/** What each recorded action is called. The rest of the sentence is what it was about. */
const WORDS: Record<string, string> = {
  'agent.connected': 'connected on',
  'agent.disconnected': 'disconnected',
  'agent.stopped': 'stopped',
  'agent.resumed': 'let work again:',
  'agent.offer.accepted': 'will work on the campaign',
  'agent.offer.declined': 'will not work on the campaign',
  'agent.permission.proposed': 'proposed a permission for',
  'agent.permission.approved': 'gave a permission to',
  'agent.permission.revoked': 'took a permission from',
  'campaign.created': 'set up the campaign',
  'campaign.started': 'started the campaign',
  'campaign.stopped': 'stopped the campaign',
  'change_set.recorded': 'recorded a commit for',
  'integration.requested': 'asked to integrate',
  'integration.stage_recorded': 'recorded a step for integrating',
  'integration.decided': 'decided on integrating',
  'integration.rejected': 'refused to integrate',
  'knowledge.revision.approved': 'approved',
  'knowledge.revision.rejected': 'sent back',
  'lease.taken': 'took',
  'lease.released': 'let go of',
  'milestone.replanned': 'changed a milestone',
  'plan.baseline.locked': 'locked the plan:',
  'work.design.read_again': 'read the changed design of',
  'plan.campaigns.suspended_for_rebase': 'stopped the campaigns on the older plan',
  'plan.outline.detached': 'took out of the plan',
  'plan.outline.moved': 'moved in the plan',
  'plan.relation-proposal.created': 'proposed a relation',
  'plan.work-link.created': 'said what is delivered by',
  'plan.work-link.removed': 'removed what is delivered by',
  'plan.work-link.repinned': 'moved to the newest requirement:',
  'plan.work-proposal.created': 'proposed a piece of work',
  'project.codebase_target.accepted': 'accepted the repository',
  'project.codebase_target.made_primary': 'made primary:',
  'project.codebase_target.restored': 'restored the repository',
  'project.codebase_target.retired': 'retired the repository',
  'project.repository.allowed_data_changed': 'changed what GitHub may send about',
  'project.repository.connected': 'connected GitHub for',
  'project.repository.disconnected': 'disconnected GitHub for',
  'project.solo-approval.changed': 'changed who may approve checked work',
  'project.source_control_rules.changed': 'changed the rules for GitHub',
  'relationship.revoked': 'removed a relation',
  'work.approval.approved': 'approved',
  'work.approval.pending': 'took back the approval of',
  'work.approval.rejected': 'did not approve',
  'work.dependency.added': 'made wait for other work:',
  'work.dependency.removed': 'no longer waits for other work:',
  'work.item.replanned': 'changed the plan of',
  'work.package.created': 'set up the work package',
  'work.package.workthrough_recorded': 'reported on',
  'work.planned.cancelled': 'cancelled',
  'work.reported.blocked': 'is stuck on',
  'work.reported.completed': 'finished',
  'work.reported.failed': 'could not finish',
  'work.reported.inprogress': 'started on',
  'work.reported.notstarted': 'put back on the list:',
  'work.stopped.decided': 'decided about stopped work:',
  'work.verification.unverified': 'took back the check of',
  'work.verification.verified': 'checked',
};

const DECISIONS: Record<string, string> = {
  ContinueUnchanged: 'Go on as it is',
  ContinueAfterContextRefresh: 'Go on with fresh instructions',
  Supersede: 'Start it again on the current plan',
  Replan: 'Design it again first',
  Block: 'Keep it stopped',
  Cancel: 'Drop it',
};

/** What somebody did, in words. An action without words of its own is shown as it was recorded, so that nothing is hidden. */
export const historyWords = (entry: HistoryEntry): string => WORDS[entry.action] ?? entry.action.replace(/[._-]+/g, ' ');

export function historyDetail(entry: HistoryEntry): string | null {
  if (!entry.detail) return null;
  if (entry.action !== 'work.stopped.decided') return forPeople(entry.detail);
  const [kind, ...why] = entry.detail.split(': ');
  return `${DECISIONS[kind] ?? kind}: ${why.join(': ')}`;
}

export const decisionWords = (kind: string): string => DECISIONS[kind] ?? kind;
