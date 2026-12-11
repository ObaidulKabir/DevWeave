import { Link } from 'react-router-dom';
import { versionName } from '../lib/plan';
import type { PlanCoverage } from '../lib/types';
import { StateSentence } from './StateBadge';

/** Whether an application has a locked plan and all its work is in it, with the one page where that is put right. */
export function PlanCoverageLine({ coverage, onOpen }: { coverage: PlanCoverage; onOpen: () => void }) {
  const count = coverage.outside.length;
  const none = coverage.planVersion === 0;
  return (
    <p className="mt-2 flex flex-wrap items-center gap-x-2 gap-y-1 text-sm">
      {none ? <StateSentence text="No locked plan" tone="warn" /> : <StateSentence text={`Plan v${versionName(coverage.version, coverage.planVersion)} locked`} tone="ok" />}
      {!none && count > 0 ? <span className="text-amber-900">{count} of {coverage.waiting} waiting {coverage.waiting === 1 ? 'piece' : 'pieces'} of work {count === 1 ? 'is' : 'are'} not in it</span> : null}
      {none && coverage.waiting > 0 ? <span className="text-amber-900">{coverage.waiting} {coverage.waiting === 1 ? 'piece of work is' : 'pieces of work are'} waiting</span> : null}
      {none || count > 0 ? (
        <Link className="font-semibold text-[var(--signal)] hover:underline" to="/plan-versions" onClick={onOpen}>
          {none ? 'Lock a plan' : 'See which'} →
        </Link>
      ) : null}
    </p>
  );
}
