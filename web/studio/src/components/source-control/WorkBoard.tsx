import { useEffect, useState } from 'react';
import { Link } from 'react-router-dom';
import { isDecided } from '../../lib/sourceControl';
import type { IntegrationQueueItem, SourceControlFinding } from '../../lib/types';
import type { WorkFlow } from '../../lib/workFlow';
import { Deciders } from '../Deciders';
import { Panel } from '../Panel';
import { FindingList } from './FindingList';
import { IntegrationDecision, IntegrationSummary } from './IntegrationStep';
import { WorkCard } from './WorkCard';

const LINK = 'font-semibold text-[var(--signal)] hover:underline';

/** The work on its way to the main branch: first what waits for a person, then what goes on by itself, then what is merged. */
export function WorkBoard({ flows, others, unread, connected, watching, hash, base, nameOf, onChanged }: {
  flows: WorkFlow[];
  /** What belongs to none of the work above. */
  others: { queue: IntegrationQueueItem[]; findings: SourceControlFinding[] };
  /** What could not be read, in words. */
  unread: string[];
  /** Whether GitHub writes to this project. Null while that is not known. */
  connected: boolean | null;
  /** Whether a rule about pushes is on. Null while that is not known. */
  watching: boolean | null;
  hash: string;
  base: string;
  nameOf: (id?: string | null) => string;
  onChanged: () => Promise<void>;
}) {
  const inGroup = (group: WorkFlow['group']) => flows.filter((flow) => flow.group === group).sort((left, right) => right.at - left.at);
  const [you, going, merged] = [inGroup('you'), inGroup('going'), inGroup('merged')];
  const cards = (list: WorkFlow[], label: string) => <ul aria-label={label} className="space-y-3">{list.map((flow) => <WorkCard key={flow.row.id} flow={flow} base={base} nameOf={nameOf} onChanged={onChanged} />)}</ul>;
  // A link to merged work opens the list it is in.
  const wanted = merged.some(({ row }) => hash === `#package-${row.packageId}` || row.itemIds.some((id) => hash === `#item-${id}`));
  const [open, setOpen] = useState(wanted);
  useEffect(() => {
    if (wanted) setOpen(true);
  }, [wanted]);

  return (
    <div className="space-y-6">
      {unread.length > 0 ? <p role="alert" className="panel rounded-2xl px-5 py-4 text-sm text-[var(--danger)]">Could not be read: {unread.join(', ')}. What you see may be incomplete. Reload the page to try again.</p> : null}

      <section id="integration" className="scroll-mt-4 space-y-3">
        <h2 className="font-display text-xl font-bold">Needs you{you.length > 0 ? ` (${you.length})` : ''}</h2>
        {you.length > 0 ? cards(you, 'Needs you') : <p className="text-sm text-[var(--muted)]">Nothing is waiting for you.</p>}
      </section>

      <section className="space-y-3">
        <h2 className="font-display text-xl font-bold">Under way{going.length > 0 ? ` (${going.length})` : ''}</h2>
        {going.length > 0 ? cards(going, 'Under way') : (
          <p className="text-sm text-[var(--muted)]">
            {flows.length > 0 ? 'No other work is on its way.' : <>
              Nothing yet. Work shows up here when an agent reports a commit{connected === false ? <>, and with its pull requests once you <Link className={LINK} to="/source-control#github">connect GitHub</Link></> : ', or when the branch of a pull request names it'}.
            </>}
          </p>
        )}
      </section>

      {merged.length > 0 ? (
        <details open={open} onToggle={(event) => setOpen(event.currentTarget.open)}>
          <summary className="font-display cursor-pointer text-xl font-bold">Merged ({merged.length})</summary>
          <div className="mt-3">{cards(merged, 'Merged')}</div>
        </details>
      ) : null}

      <div id="noticed" className="scroll-mt-4">
        {others.queue.length + others.findings.length > 0 ? (
          <Panel title="Not part of any work above" subtitle="DevWeave was told about it, but cannot say which work it belongs to.">
            <div className="space-y-4 px-5 py-4 text-sm">
              {others.queue.map((item) => (
                <div key={item.id}>
                  <IntegrationSummary item={item} />
                  {isDecided(item.status) ? null : <Deciders instead="An Owner or Admin records the next step."><IntegrationDecision item={item} base={base} onChanged={onChanged} /></Deciders>}
                </div>
              ))}
              {others.findings.length > 0 ? <FindingList findings={others.findings} nameOf={nameOf} /> : null}
            </div>
          </Panel>
        ) : null}
        {watching === false ? <p className="text-sm text-[var(--muted)]">DevWeave does not compare pushes with your rules yet. You switch that on under <Link className={LINK} to="/source-control#controls">Rules for agents</Link>.</p> : null}
      </div>
    </div>
  );
}
