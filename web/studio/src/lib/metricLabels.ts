/** Readable names for the metrics the control plane reports, so tiles do not show internal keys. */
const KNOWN: Record<string, string> = {
  'knowledge.total_items': 'Knowledge items',
  'knowledge.approved_items': 'Approved knowledge',
  'knowledge.verified_items': 'Verified knowledge',
  'knowledge.verification_coverage': 'Verification coverage',
  'work.completion_estimate': 'Work reported complete',
  'closedloop.traceability_coverage': 'Requirement traceability',
  'closedloop.freshness': 'Knowledge freshness',
  'closedloop.actionability': 'Actionability',
  'closedloop.requirement_verification_coverage': 'Requirements verified',
};

/**
 * "knowledge.verification_coverage" becomes "Verification coverage". Unknown keys are made readable too rather than
 * shown raw: the namespace is dropped, underscores become spaces and the first letter is capitalised.
 */
export function humanizeMetric(key: string): string {
  const known = KNOWN[key];
  if (known) return known;
  const tail = key.includes('.') ? key.slice(key.lastIndexOf('.') + 1) : key;
  const words = tail.replace(/[_-]+/g, ' ').trim();
  return words ? words.charAt(0).toUpperCase() + words.slice(1) : key;
}
