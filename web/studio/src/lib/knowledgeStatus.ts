import type { KnowledgeItem } from './types';

/** Where a design item stands, in words, instead of its state, review and verification codes. */
export function describeItem(item: Pick<KnowledgeItem, 'state' | 'reviewState' | 'verificationState' | 'currentRevisionId'>): { text: string; tone: 'ok' | 'warn' | 'danger' | 'neutral' } {
  if (!item.currentRevisionId) return { text: 'Nothing written yet', tone: 'neutral' };
  if (item.state === 'Rejected') return { text: 'Rejected', tone: 'danger' };
  if (item.reviewState !== 'Reviewed') {
    // A new revision has to be decided again, also when an earlier one was approved.
    return { text: item.state === 'Proposed' ? 'Waiting for a decision' : 'Changed since it was approved, waiting for a decision', tone: 'warn' };
  }
  return item.verificationState === 'Verified' ? { text: 'Approved, and shown to work', tone: 'ok' } : { text: 'Approved', tone: 'ok' };
}
