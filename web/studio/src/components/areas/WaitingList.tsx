import { Link } from 'react-router-dom';
import type { AreaId } from '../../lib/areas';
import type { HistoryEntry } from '../../lib/types';
import { useWaiting, type WaitingGroup, type WaitingThing } from '../../lib/waiting';
import { useWorkspace } from '../../workspace/WorkspaceContext';
import { Deciders } from '../Deciders';
import { IntegrationDecision } from '../source-control/IntegrationStep';

const SHOWN = 4;

/**
 * Everything that waits for an Owner or Admin, by name, with what can be decided right here. `area` keeps only what belongs to one,
 * and `history` is where agents wrote what they are stuck on.
 */
export function WaitingList({ area, history = [] }: { area?: AreaId; history?: HistoryEntry[] }) {
  const { tenantId, project, live } = useWorkspace();
  const { groups, known, incomplete, reload } = useWaiting();
  const decides = project?.mayManage !== false;
  const own = area ? groups.filter((group) => group.area === area) : groups;
  const total = own.reduce((sum, group) => sum + group.count, 0);
  const base = `/tenants/${tenantId}/projects/${project?.id}`;
  if (!live || !project) return null;

  return (
    <section aria-label={decides ? 'Needs you' : 'Waits for an Owner or Admin'} className="space-y-3">
      <h2 className="font-display text-xl font-bold">
        {decides ? 'Needs you' : 'Waits for an Owner or Admin'}{total > 0 ? ` (${total})` : ''}
      </h2>
      {incomplete ? <p role="alert" className="text-sm text-amber-900">Some of this could not be read, so there may be more. It is tried again by itself.</p> : null}
      {!known ? <p className="text-sm text-[var(--muted)]" role="status">Looking…</p>
        : own.length === 0 ? (incomplete ? null : <p className="panel rounded-2xl px-5 py-4 text-sm text-[var(--muted)]">Nothing is waiting{area ? ' here' : ''}.</p>)
        : <ul className="space-y-3">{own.map((group) => <Group key={group.key} group={group} base={base} history={history} decides={decides} onChanged={reload} />)}</ul>}
    </section>
  );
}

function Group({ group, base, history, decides, onChanged }: { group: WaitingGroup; base: string; history: HistoryEntry[]; decides: boolean; onChanged: () => Promise<void> }) {
  const more = group.things.length - SHOWN;
  const why = (thing: WaitingThing) => thing.detail ?? (group.key === 'stuck' ? history.find((entry) => entry.action === 'work.reported.blocked' && entry.subject === thing.title)?.detail : null);
  return (
    <li className="panel rounded-2xl px-5 py-4 text-sm" aria-label={group.label}>
      <div className="flex flex-wrap items-start justify-between gap-3">
        <div className="min-w-0 flex-1 basis-56">
          <p className="text-base font-semibold">{group.label}</p>
          <p className="mt-0.5 text-[var(--muted)]">{group.hint}</p>
        </div>
        <Link className="btn btn-ghost text-xs" to={group.to}>{decides ? group.action : 'Look at it'}</Link>
      </div>
      {group.things.length > 0 ? (
        <ul className="mt-3 space-y-2">
          {group.things.slice(0, SHOWN).map((thing) => (
            <li key={thing.id} className="rounded-xl bg-[var(--paper)] px-4 py-2.5">
              <Link className="break-words font-semibold text-[var(--signal)] hover:underline" to={thing.to}>{thing.title}</Link>
              {why(thing) ? <p className="mt-0.5 break-words text-[var(--muted)]">{why(thing)}</p> : null}
              {thing.away ? <a className="mt-1 inline-block text-xs font-semibold text-[var(--signal)] hover:underline" href={thing.away.url} target="_blank" rel="noreferrer">{thing.away.text} ↗</a> : null}
              {thing.integration ? <Deciders instead={null}><IntegrationDecision item={thing.integration} base={base} onChanged={onChanged} brief /></Deciders> : null}
            </li>
          ))}
        </ul>
      ) : null}
      {more > 0 ? <p className="mt-2 text-xs text-[var(--muted)]">and {more} more</p> : null}
    </li>
  );
}
