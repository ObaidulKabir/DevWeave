import { Link } from 'react-router-dom';
import type { AreaPageLink } from '../../lib/areas';
import { useWorkspace } from '../../workspace/WorkspaceContext';

/** The pages that draw the plan, each with a small sketch of what it shows and how much there is to see. */
export function PlanPictures({ pages }: { pages: AreaPageLink[] }) {
  const { knowledge, relationships, workItems, milestones } = useWorkspace();
  const some = (n: number, one: string, many: string) => `${n} ${n === 1 ? one : many}`;
  const connections = some(relationships.filter((relation) => relation.status === 'Active').length, 'connection', 'connections');
  const waits = workItems.filter((item) => (item.dependsOn?.length ?? 0) > 0).length;
  const there = {
    knowledge: knowledge.length === 0 ? 'Nothing yet' : `${some(knowledge.length, 'item', 'items')}, ${connections}`,
    work: workItems.length === 0 ? 'Nothing yet' : `${some(workItems.length, 'piece of work', 'pieces of work')} in ${some(milestones.length, 'milestone', 'milestones')}, ${some(waits, 'waits', 'wait')} for other work`,
    map: knowledge.length + workItems.length === 0 ? 'Nothing yet' : 'Everything above, together',
  };
  return (
    <section aria-labelledby="pictures-title" className="space-y-3">
      <h2 id="pictures-title" className="font-display text-xl font-bold">See the plan</h2>
      <ul className="grid gap-4 md:grid-cols-3">
        {pages.flatMap(({ picture, to, label, says }) => (picture ? [(
          <li key={to}>
            <Link to={to} className="panel block h-full overflow-hidden rounded-2xl text-sm transition hover:bg-teal-50/60">
              <Sketch of={picture} />
              <span className="block px-5 pb-4 pt-3">
                <span className="block text-base font-semibold text-[var(--signal)]">{label}</span>
                <span className="mt-0.5 block font-semibold">{there[picture]}</span>
                <span className="mt-1 block text-[var(--muted)]">{says}</span>
              </span>
            </Link>
          </li>
        )] : []))}
      </ul>
    </section>
  );
}

const CARDS = {
  knowledge: [[24, 18, '#7c3aed'], [24, 54, '#7c3aed'], [104, 36, '#0e7490'], [184, 18, '#a21caf'], [184, 54, '#a21caf']],
  work: [[44, 16, '#b45309'], [44, 54, '#b45309'], [164, 16, '#b45309'], [164, 54, '#b45309']],
  map: [[16, 36, '#7c3aed'], [80, 16, '#0e7490'], [80, 56, '#0e7490'], [192, 16, '#b45309'], [192, 56, '#b45309']],
} as const;
const LINES = {
  knowledge: [['M72 27 H88 V45 H104', '#2563eb'], ['M72 63 H88 V45', '#2563eb'], ['M152 45 H168 V27 H184', '#c2410c'], ['M168 45 V63 H184', '#c2410c']],
  work: [['M92 25 C112 25 112 63 92 63', '#b45309'], ['M92 25 C128 25 128 63 164 63', '#b45309']],
  map: [['M64 45 C72 45 72 25 80 25', '#2563eb'], ['M64 45 C72 45 72 65 80 65', '#2563eb'], ['M128 25 C160 25 160 65 192 65', '#7c3aed'], ['M128 65 C160 65 160 25 192 25', '#7c3aed']],
} as const;

/** A drawing of the kind of picture behind the link, not of the plan itself. */
function Sketch({ of }: { of: 'knowledge' | 'work' | 'map' }) {
  return (
    <svg viewBox="0 0 256 90" className="block h-24 w-full border-b border-[var(--line)] bg-[var(--paper)]" aria-hidden="true">
      {of === 'work' ? [32, 152].map((x) => <rect key={x} x={x} y="6" width="76" height="78" rx="6" fill="#fff7ed" stroke="#e8b07a" />) : null}
      {LINES[of].map(([d, colour]) => <path key={d} d={d} fill="none" stroke={colour} strokeWidth="1.75" />)}
      {CARDS[of].map(([x, y, colour]) => (
        <g key={`${x}-${y}`}>
          <rect x={x} y={y} width="48" height="18" rx="4" fill="#fff" stroke="#c9d4e3" />
          <rect x={x} y={y} width="3" height="18" rx="1.5" fill={colour} />
          <rect x={x + 9} y={y + 7} width="28" height="4" rx="2" fill="#cbd5e1" />
        </g>
      ))}
    </svg>
  );
}
