import type { PlanBreakdown } from '../lib/types';

type WorkDraft = {
  ref: string;
  key: string;
  title: string;
  dependsOnRefs?: string[] | null;
};

type KnowledgeDraft = { ref: string; key: string; title: string };

const NODE_W = 172;
const NODE_H = 44;
const GAP_X = 64;
const GAP_Y = 14;
const PAD = 8;

const WARNING_LABELS: Record<string, string> = {
  'flat-plan': 'No dependencies',
  'work-without-requirement': 'Work with no requirement',
  'uncovered-requirement': 'Requirement with no work',
  'isolated-work': 'Isolated work',
  'mostly-sequential': 'Mostly one chain',
  'wide-join': 'Wide join',
  'thin-work-description': 'Thin description',
  'no-work': 'No work',
};

function Tile({ label, value, hint }: { label: string; value: string; hint?: string }) {
  return (
    <div className="rounded-xl border border-[var(--line)] bg-white px-3 py-2">
      <p className="text-[11px] uppercase tracking-[0.12em] text-[var(--muted)]">{label}</p>
      <p className="font-display text-xl font-bold">{value}</p>
      {hint ? <p className="text-[11px] text-[var(--muted)]">{hint}</p> : null}
    </div>
  );
}

/**
 * How well a plan proposal breaks requirements down into interdependent work: the shape of the graph, what an
 * agent could start straight away, and where the breakdown looks thin. Items the owner has unticked for approval
 * are shown faded, so the graph always reflects what would actually be created.
 */
export function PlanBreakdownView({
  breakdown,
  work,
  knowledge,
  included,
}: {
  breakdown: PlanBreakdown;
  work: WorkDraft[];
  knowledge: KnowledgeDraft[];
  /** Work refs that will be created; omit to show everything at full strength. */
  included?: ReadonlySet<string>;
}) {
  const { metrics, levels, criticalPath, warnings } = breakdown;

  const labelFor = (ref: string): string => {
    const item = work.find((w) => w.ref === ref);
    if (item) return `${item.key} · ${item.title}`;
    const requirement = knowledge.find((k) => k.ref === ref);
    return requirement ? `${requirement.key} · ${requirement.title}` : ref;
  };

  // Lay the graph out in columns by depth: items that can start first on the left, what they unblock to the right.
  const byLevel = new Map<number, WorkDraft[]>();
  for (const item of work) {
    const level = levels[item.ref] ?? 0;
    byLevel.set(level, [...(byLevel.get(level) ?? []), item]);
  }
  const maxLevel = Math.max(0, ...byLevel.keys());
  const maxRows = Math.max(1, ...[...byLevel.values()].map((items) => items.length));
  const position = new Map<string, { x: number; y: number }>();
  for (const [level, items] of byLevel) {
    items.forEach((item, row) => {
      position.set(item.ref, { x: PAD + level * (NODE_W + GAP_X), y: PAD + row * (NODE_H + GAP_Y) });
    });
  }
  const width = PAD * 2 + (maxLevel + 1) * NODE_W + maxLevel * GAP_X;
  const height = PAD * 2 + maxRows * NODE_H + (maxRows - 1) * GAP_Y;

  const onCritical = new Set<string>();
  criticalPath.forEach((ref, index) => {
    if (index > 0) onCritical.add(`${criticalPath[index - 1]}>${ref}`);
  });
  const faded = (ref: string) => included !== undefined && !included.has(ref);

  const edges = work.flatMap((item) =>
    (item.dependsOnRefs ?? [])
      .filter((dep) => position.has(dep) && position.has(item.ref))
      .map((dep) => ({ from: dep, to: item.ref })),
  );

  return (
    <section aria-labelledby="breakdown-title" className="space-y-4">
      <div>
        <h3 id="breakdown-title" className="font-display text-lg font-bold">Breakdown</h3>
        <p className="mt-1 text-sm text-[var(--muted)]">
          How the requirements were broken down into work that agents can claim in dependency order.
        </p>
      </div>

      <div className="grid grid-cols-2 gap-3 sm:grid-cols-5">
        <Tile label="Work items" value={String(metrics.workItems)} hint={`${metrics.dependencyEdges} dependencies`} />
        <Tile label="Ready at start" value={String(metrics.readyAtStart)} hint="agents can begin now" />
        <Tile label="Longest chain" value={String(metrics.longestChain)} hint="one after another" />
        <Tile label="Most in parallel" value={String(metrics.maxParallel)} hint="at one level" />
        <Tile
          label="Requirements covered"
          value={metrics.requirements === 0 ? 'n/a' : `${metrics.requirementsCovered}/${metrics.requirements}`}
          hint="have linked work"
        />
      </div>

      {warnings.length === 0 ? (
        <p className="rounded-xl border border-emerald-200 bg-emerald-50 px-4 py-3 text-sm text-emerald-900" role="status">
          No warnings: the breakdown has dependencies, every item is linked to a requirement, and nothing is left out.
        </p>
      ) : (
        <ul className="space-y-2" aria-label="Breakdown warnings">
          {warnings.map((warning) => (
            <li key={warning.code} className="rounded-xl border border-amber-200 bg-amber-50 px-4 py-3 text-sm text-amber-950">
              <p className="font-semibold">{WARNING_LABELS[warning.code] ?? warning.code}</p>
              <p className="mt-0.5">{warning.message}</p>
              {warning.refs.length > 0 ? (
                <p className="mt-1 text-xs text-amber-900">
                  {warning.refs.slice(0, 8).map(labelFor).join(' · ')}
                  {warning.refs.length > 8 ? ` · and ${warning.refs.length - 8} more` : ''}
                </p>
              ) : null}
            </li>
          ))}
        </ul>
      )}

      {work.length > 0 ? (
        <div>
          <p className="mb-2 text-xs text-[var(--muted)]">
            Work flows left to right: an item waits for everything with a line into it. The highlighted line is the longest chain.
          </p>
          <div className="overflow-x-auto rounded-xl border border-[var(--line)] bg-white">
            <svg
              width={width}
              height={height}
              viewBox={`0 0 ${width} ${height}`}
              role="img"
              aria-label={`Dependency graph of ${work.length} work items; the longest chain has ${metrics.longestChain}.`}
            >
              {edges.map(({ from, to }) => {
                const a = position.get(from)!;
                const b = position.get(to)!;
                const x1 = a.x + NODE_W;
                const y1 = a.y + NODE_H / 2;
                const x2 = b.x;
                const y2 = b.y + NODE_H / 2;
                const critical = onCritical.has(`${from}>${to}`);
                return (
                  <path
                    key={`${from}>${to}`}
                    d={`M ${x1} ${y1} C ${x1 + GAP_X / 2} ${y1}, ${x2 - GAP_X / 2} ${y2}, ${x2} ${y2}`}
                    fill="none"
                    stroke={critical ? '#b45309' : '#94a3b8'}
                    strokeWidth={critical ? 2.5 : 1.25}
                    opacity={faded(from) || faded(to) ? 0.25 : 1}
                  />
                );
              })}
              {work.map((item) => {
                const spot = position.get(item.ref)!;
                const critical = criticalPath.includes(item.ref);
                return (
                  <g key={item.ref} opacity={faded(item.ref) ? 0.35 : 1}>
                    <title>{`${item.key} · ${item.title}`}</title>
                    <rect
                      x={spot.x}
                      y={spot.y}
                      width={NODE_W}
                      height={NODE_H}
                      rx={8}
                      fill={critical ? '#fffbeb' : '#f8fafc'}
                      stroke={critical ? '#b45309' : '#cbd5e1'}
                    />
                    <text x={spot.x + 10} y={spot.y + 18} fontSize="11" fontWeight="700" fill="#0f172a">
                      {item.key.length > 22 ? `${item.key.slice(0, 21)}…` : item.key}
                    </text>
                    <text x={spot.x + 10} y={spot.y + 34} fontSize="10" fill="#475569">
                      {item.title.length > 26 ? `${item.title.slice(0, 25)}…` : item.title}
                    </text>
                  </g>
                );
              })}
            </svg>
          </div>
        </div>
      ) : null}
    </section>
  );
}
