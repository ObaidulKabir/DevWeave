import { Link } from 'react-router-dom';
import { versionName } from '../lib/plan';
import type { PlanCoverage } from '../lib/types';
import { EmptyState, Panel } from './Panel';

const REASONS: { reason: string; title: string; help: string }[] = [
  { reason: 'NamesNoRequirement', title: 'Does not say what it builds', help: 'On the Work page, connect it to the approved requirement it builds.' },
  { reason: 'NotInLockedPlan', title: 'Builds something the locked plan does not hold', help: 'Lock the next version if the requirement is new or was changed. If it was already locked, connect the work to it again on the Work page.' },
];

/** Work that has not started and that the locked plan does not cover, by what has to be done about it. */
export function WorkOutsidePlanPanel({ coverage }: { coverage: PlanCoverage | null }) {
  const known = new Set(REASONS.map((group) => group.reason));
  const groups = coverage
    ? [...REASONS, { reason: '', title: 'Not in the locked plan', help: '' }]
        .map((group) => ({ ...group, work: coverage.outside.filter((item) => (group.reason ? item.reason === group.reason : !known.has(item.reason))) }))
        .filter((group) => group.work.length > 0)
    : [];
  return (
    <Panel title="Work that is not in the locked plan" subtitle="Agents should build only what the locked plan holds. This is the work that has not started and does not fit it yet.">
      {!coverage ? (
        <EmptyState label="Not known yet." />
      ) : coverage.planVersion === 0 ? (
        <EmptyState label={coverage.waiting === 0
          ? 'No plan is locked, and no work is waiting.'
          : `No plan is locked yet, and ${coverage.waiting} ${coverage.waiting === 1 ? 'piece of work is' : 'pieces of work are'} waiting. Lock the first version above.`} />
      ) : groups.length === 0 ? (
        <EmptyState label={coverage.waiting === 0 ? 'No work is waiting.' : `All work that is waiting is in version ${versionName(coverage.version, coverage.planVersion)}.`} />
      ) : (
        <div className="space-y-5 p-5">
          {groups.map((group) => (
            <section key={group.reason || 'other'} aria-label={group.title}>
              <h3 className="text-sm font-semibold">{group.title} <span className="font-normal text-[var(--muted)]">({group.work.length})</span></h3>
              {group.help ? <p className="mt-1 text-xs text-[var(--muted)]">{group.help}</p> : null}
              <ul className="mt-2 max-h-72 divide-y divide-[var(--line)] overflow-y-auto rounded-lg border border-[var(--line)]">
                {group.work.map((item) => (
                  <li key={item.id} className="px-4 py-2 text-sm">
                    <Link className="break-words hover:underline" to={`/work?item=${item.id}`}>
                      <span className="font-mono text-xs font-semibold text-[var(--signal)]">{item.key}</span> {item.title}
                    </Link>
                  </li>
                ))}
              </ul>
            </section>
          ))}
        </div>
      )}
    </Panel>
  );
}
