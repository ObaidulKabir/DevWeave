import { useId, useLayoutEffect, useRef, useState } from 'react';
import { apiFetch } from '../../lib/api';
import { useTemplates } from '../../lib/catalogue';
import { KnowledgeKindMark } from '../KnowledgeKindMark';
import { knowledgeKind } from '../../lib/knowledgeKind';
import { dependencyOrder } from '../../lib/planMapWork';
import type { Box } from '../../lib/relationRoutes';
import type { KnowledgeItem, Milestone, WorkItem } from '../../lib/types';
import { pinPath, waitPath, type WorkLine } from '../../lib/workLines';
import type { WorkStatus } from '../../lib/workStatus';
import { useWorkspace } from '../../workspace/WorkspaceContext';
import { MilestoneForm, WorkForm } from './WorkPlanForms';

type Mode = 'place' | 'waits' | 'pin';

const DOT: Record<WorkStatus['tone'], string> = { attention: 'bg-amber-500', active: 'bg-sky-500', calm: 'bg-slate-300', good: 'bg-emerald-500' };

const MODES: { id: Mode; label: string; hint: string }[] = [
  {
    id: 'place',
    label: 'Place in a milestone',
    hint: 'Click a work item, then Place here on the milestone that should hold it. You can also drag the card into a column.',
  },
  {
    id: 'waits',
    label: 'This waits for',
    hint: 'Click the work item that waits, then the work item it must wait for. Click that pair again to remove the wait.',
  },
  {
    id: 'pin',
    label: 'Pin knowledge',
    hint: 'Click a work item, then each knowledge item it builds. Click a knowledge item again to drop that pin. One work item can pin many knowledge items, and one knowledge item can be pinned to many work items.',
  },
];

/**
 * The relation board for one application: milestone columns hold work items, an amber line is a wait,
 * and a violet line is a pin to knowledge. The three modes write those relations.
 */
export function WorkRelationBoard({ onOpen, statusOf }: { onOpen: (id: string) => void; statusOf?: (id: string) => WorkStatus | undefined }) {
  const { tenantId, project, live, busy, run, refresh, workItems, milestones, knowledge, outline } = useWorkspace();
  const templates = useTemplates();
  const [mode, setMode] = useState<Mode>('place');
  const [pickedWorkId, setPickedWorkId] = useState<string | null>(null);
  const [note, setNote] = useState<string | null>(null);
  const [creating, setCreating] = useState<'work' | 'milestone' | null>(null);
  const [createMilestoneId, setCreateMilestoneId] = useState('');
  const [hoverId, setHoverId] = useState<string | null>(null);
  const [lines, setLines] = useState<WorkLine[]>([]);
  const canvas = useRef<HTMLDivElement>(null);
  const marker = useId();

  const pinnable = knowledge.filter(
    (item) => item.currentRevisionId && item.reviewState === 'Reviewed' && outline.nodes.some((node) => node.itemId === item.id),
  );
  const pickedWork = workItems.find((item) => item.id === pickedWorkId) ?? null;
  const columns = [
    ...milestones.map((milestone) => ({
      id: milestone.id,
      label: `${milestone.key} · ${milestone.title}`,
      items: dependencyOrder(workItems.filter((item) => item.milestoneId === milestone.id)),
    })),
    {
      id: '',
      label: 'Outside a milestone',
      items: dependencyOrder(workItems.filter((item) => !milestones.some((milestone) => milestone.id === item.milestoneId))),
    },
  ];

  /** The card whose lines stand out: the one pointed at, or else the one picked. */
  const focusId = hoverId ?? pickedWorkId;
  const keyOf = (id: string) => workItems.find((item) => item.id === id)?.key ?? knowledge.find((item) => item.id === id)?.key ?? 'something';

  useLayoutEffect(() => {
    const board = canvas.current;
    if (!board) return;
    let gone = false;
    const draw = () => {
      if (gone) return;
      const origin = board.getBoundingClientRect();
      const boxes = (attribute: string) => new Map([...board.querySelectorAll<HTMLElement>(`[${attribute}]`)].map((card): [string, Box] => {
        const rect = card.getBoundingClientRect();
        return [card.getAttribute(attribute)!, { left: rect.left - origin.left, right: rect.right - origin.left, top: rect.top - origin.top, bottom: rect.bottom - origin.top }];
      }));
      const work = boxes('data-work-id');
      const pinned = boxes('data-knowledge-id');
      const waits = workItems.flatMap((item) => (item.dependsOn ?? []).map((from) => ({ from, to: item.id })));
      const next = [
        ...waits.flatMap(({ from, to }, index): WorkLine[] => {
          const [start, end] = [work.get(from), work.get(to)];
          return start && end ? [{ id: `${from}>${to}`, from, to, kind: 'wait', d: waitPath(start, end, index) }] : [];
        }),
        // Every pin at once would be a web over the cards, so only those of one piece of work are drawn.
        ...outline.links.filter((link) => link.workItemId === focusId).flatMap((link): WorkLine[] => {
          const [start, end] = [work.get(link.workItemId), pinned.get(link.knowledgeItemId)];
          return start && end ? [{ id: `${link.workItemId}^${link.knowledgeItemId}`, from: link.workItemId, to: link.knowledgeItemId, kind: 'pin', d: pinPath(start, end) }] : [];
        }),
      ];
      setLines((current) => (JSON.stringify(current) === JSON.stringify(next) ? current : next));
    };
    draw();
    const frame = requestAnimationFrame(draw);
    let observer: ResizeObserver | undefined;
    if (typeof ResizeObserver !== 'undefined') {
      observer = new ResizeObserver(draw);
      observer.observe(board);
      board.querySelectorAll('[data-work-id]').forEach((card) => observer!.observe(card));
    }
    void document.fonts?.ready.then(draw);
    return () => {
      gone = true;
      cancelAnimationFrame(frame);
      observer?.disconnect();
    };
  }, [workItems, milestones, knowledge, outline, templates, focusId]);

  function chooseMode(next: Mode) {
    setMode(next);
    setPickedWorkId(null);
    setNote(null);
  }

  async function place(item: WorkItem, milestoneId: string) {
    if (!tenantId || !project) return;
    const next = milestoneId || null;
    if ((item.milestoneId ?? null) === next) {
      setNote(`${item.key} is already there.`);
      return;
    }
    const saved = await run(async () => {
      await apiFetch(`/tenants/${tenantId}/projects/${project.id}/work-items/${item.id}/milestone`, {
        method: 'POST',
        body: JSON.stringify({
          milestoneId: next,
          reason: 'Placed on the relation board.',
          expectedVersion: item.version ?? 1,
        }),
      });
      return true;
    });
    if (!saved) return;
    setNote(`${item.key} now sits in ${columnName(milestones, milestoneId)}.`);
    setPickedWorkId(null);
    await refresh();
  }

  async function toggleWait(waiting: WorkItem, earlier: WorkItem) {
    if (!tenantId || !project || waiting.id === earlier.id) return;
    const already = (waiting.dependsOn ?? []).includes(earlier.id);
    const saved = await run(async () => {
      await apiFetch(`/tenants/${tenantId}/projects/${project.id}/work-items/${waiting.id}/dependencies${already ? '/remove' : ''}`, {
        method: 'POST',
        body: JSON.stringify({ dependsOnId: earlier.id }),
      });
      return true;
    });
    if (!saved) return;
    setNote(already ? `${waiting.key} no longer waits for ${earlier.key}.` : `${waiting.key} waits for ${earlier.key}.`);
    await refresh();
  }

  async function togglePin(item: KnowledgeItem, work: WorkItem) {
    if (!tenantId || !project || !item.currentRevisionId) return;
    const already = outline.links.some((link) => link.workItemId === work.id && link.knowledgeItemId === item.id);
    const base = `/tenants/${tenantId}/projects/${project.id}/plan/work-links`;
    const saved = await run(async () => {
      await apiFetch(already ? `${base}/remove` : base, {
        method: 'POST',
        body: JSON.stringify(
          already
            ? { workItemId: work.id, knowledgeItemId: item.id }
            : { workItemId: work.id, knowledgeItemId: item.id, revisionId: item.currentRevisionId },
        ),
      });
      return true;
    });
    if (!saved) return;
    setNote(already ? `${work.key} is no longer pinned to ${item.key}.` : `${work.key} is pinned to ${item.key}.`);
    await refresh();
  }

  function clickWork(item: WorkItem) {
    onOpen(item.id);
    if (mode === 'place') {
      setPickedWorkId(item.id);
      setNote(`Place ${item.key}. Choose a column.`);
      return;
    }
    if (mode === 'waits') {
      if (!pickedWork || pickedWork.id === item.id) {
        setPickedWorkId(item.id);
        setNote(`${item.key} waits for… click the work item it must wait for.`);
        return;
      }
      void toggleWait(pickedWork, item);
      return;
    }
    setPickedWorkId(item.id);
    const count = outline.links.filter((link) => link.workItemId === item.id).length;
    setNote(
      count === 0
        ? `${item.key} has no pin yet. Click each knowledge item it builds.`
        : `${item.key} is pinned to ${count} knowledge item${count === 1 ? '' : 's'}. Click more to add, or a pinned one to drop it.`,
    );
  }

  const hint = MODES.find((entry) => entry.id === mode)?.hint;

  return (
    <section id="board" className="panel scroll-mt-4 rounded-2xl p-5" aria-label="Relation board">
      <p className="text-[11px] font-semibold uppercase tracking-[0.18em] text-[var(--signal)]">Relation board</p>
      <h3 className="font-display mt-1 text-lg font-bold">How the work items fit together</h3>
      <p className="mt-1 max-w-3xl text-sm text-[var(--muted)]">
        Each column is a milestone and the cards in it are its work items. An amber line runs from the work that must finish first to the work that waits for it. Point at a card, or click it, to see its violet lines to the knowledge it builds.
      </p>
      <div className="mt-3 flex flex-wrap gap-2" role="group" aria-label="Add to the board">
        <button
          type="button"
          className={creating === 'work' ? 'btn btn-primary text-xs' : 'btn btn-ghost text-xs'}
          aria-pressed={creating === 'work'}
          disabled={!live || busy}
          onClick={() => {
            setCreating((current) => (current === 'work' ? null : 'work'));
            setCreateMilestoneId('');
          }}
        >
          New work item
        </button>
        <button
          type="button"
          className={creating === 'milestone' ? 'btn btn-primary text-xs' : 'btn btn-ghost text-xs'}
          aria-pressed={creating === 'milestone'}
          disabled={!live || busy}
          onClick={() => setCreating((current) => (current === 'milestone' ? null : 'milestone'))}
        >
          New milestone
        </button>
      </div>
      {creating === 'work' ? (
        <div className="mt-3 rounded-2xl border border-[#c9d4e3] bg-white">
          <WorkForm
            initialMilestoneId={createMilestoneId}
            onCreated={(id) => {
              setCreating(null);
              setNote('The new work item is on the board.');
              onOpen(id);
            }}
          />
        </div>
      ) : null}
      {creating === 'milestone' ? (
        <div className="mt-3 rounded-2xl border border-[#e8b07a] bg-[#fff7ed]">
          <MilestoneForm
            onCreated={(milestone) => {
              setCreating(null);
              setNote(`${milestone.key} is a new column on the board.`);
            }}
          />
        </div>
      ) : null}
      <div className="mt-3 flex flex-wrap gap-2" role="group" aria-label="Which relation to compose">
        {MODES.map((entry) => (
          <button
            key={entry.id}
            type="button"
            className={mode === entry.id ? 'btn btn-primary text-xs' : 'btn btn-ghost text-xs'}
            aria-pressed={mode === entry.id}
            onClick={() => chooseMode(entry.id)}
          >
            {entry.label}
          </button>
        ))}
      </div>
      <p className="mt-2 text-sm text-[var(--muted)]">{hint}</p>
      {note ? <p className="mt-2 text-sm font-semibold text-[var(--ink)]">{note}</p> : null}

      <div ref={canvas} className="relative isolate">
      {lines.length > 0 ? (
        // Behind the cards, so that no line hides a word.
        <svg
          className="pointer-events-none absolute left-0 top-0 z-[1] h-full w-full overflow-visible"
          role="img"
          aria-label={lines.map((line) => (line.kind === 'wait' ? `${keyOf(line.to)} waits for ${keyOf(line.from)}` : `${keyOf(line.from)} builds ${keyOf(line.to)}`)).join('. ')}
        >
          <defs>
            {(['wait', 'pin'] as const).map((kind) => (
              <marker key={kind} id={`${marker}${kind}`} viewBox="0 0 8 8" refX="7.5" refY="4" markerWidth="8" markerHeight="8" markerUnits="userSpaceOnUse" orient="auto">
                <path d="M0 0.6 L8 4 L0 7.4 Z" fill={LINE[kind]} />
              </marker>
            ))}
          </defs>
          {lines.map((line) => {
            const near = focusId === line.from || focusId === line.to;
            return (
              <path key={line.id} d={line.d} fill="none" stroke={LINE[line.kind]} strokeWidth={near ? 2.5 : 1.75} opacity={!focusId || near ? 1 : 0.25} markerEnd={`url(#${marker}${line.kind})`} />
            );
          })}
        </svg>
      ) : null}
      <div className="mt-4">
        <h4 className="text-xs font-semibold uppercase tracking-wide text-violet-800">Knowledge you can pin</h4>
        {pinnable.length === 0 ? (
          <p className="mt-1 text-xs text-[var(--muted)]">No approved outline item is ready to pin.</p>
        ) : (
          <div className="mt-2 flex flex-wrap gap-2">
            {pinnable.map((item) => {
              const pinnedHere = Boolean(
                pickedWork && outline.links.some((link) => link.workItemId === pickedWork.id && link.knowledgeItemId === item.id),
              );
              const lit = outline.links.some((link) => link.workItemId === focusId && link.knowledgeItemId === item.id);
              const kind = knowledgeKind(item.typeId, templates);
              return (
                <button
                  key={item.id}
                  type="button"
                  disabled={!live || busy || mode !== 'pin'}
                  aria-pressed={pinnedHere}
                  data-knowledge-id={item.id}
                  className={`relative z-[2] rounded-2xl border px-3 py-1.5 text-left text-xs font-semibold ${kind.chip} ${lit ? 'ring-2 ring-violet-600' : ''}`}
                  onClick={() => {
                    if (!pickedWork) {
                      setNote('Click a work item first. It can pin more than one knowledge item.');
                      return;
                    }
                    void togglePin(item, pickedWork);
                  }}
                >
                  <span className="block">
                    {item.key} · {item.title}
                    {pinnedHere ? ' · pinned' : ''}
                  </span>
                  <span className="mt-1 block">
                    <KnowledgeKindMark typeId={item.typeId} templates={templates} />
                  </span>
                </button>
              );
            })}
          </div>
        )}
      </div>

      {!live && workItems.length === 0 && milestones.length === 0 ? (
        <p className="mt-4 text-sm text-[var(--muted)]">Sign in to arrange the work items.</p>
      ) : (
        <div className="mt-6 grid gap-x-8 gap-y-4 md:grid-cols-2 xl:grid-cols-3">
          {columns.map((column) => (
            <div
              key={column.id || 'outside'}
              className="min-h-36 rounded-2xl border border-[#e8b07a] bg-[#fff7ed] p-3 pr-7"
              onDragOver={(event) => {
                if (mode === 'place') event.preventDefault();
              }}
              onDrop={(event) => {
                event.preventDefault();
                const id = event.dataTransfer.getData('text/work-item-id');
                const item = workItems.find((entry) => entry.id === id);
                if (item) void place(item, column.id);
              }}
            >
              <div className="flex items-start justify-between gap-2">
                <h4 className="text-sm font-semibold text-[#92400e]">{column.label}</h4>
                <span className="text-xs text-[var(--muted)]">{column.items.length}</span>
              </div>
              {mode === 'place' && pickedWork ? (
                <button
                  type="button"
                  className="btn btn-ghost relative z-[2] mt-2 px-2 py-1 text-xs"
                  disabled={!live || busy}
                  onClick={() => void place(pickedWork, column.id)}
                >
                  Place {pickedWork.key} here
                </button>
              ) : null}
              <ul className="mt-2 space-y-2">
                {column.items.map((item) => (
                  <li key={item.id}>
                    <WorkCard
                      item={item}
                      workItems={workItems}
                      knowledge={knowledge}
                      templates={templates}
                      links={outline.links}
                      status={statusOf?.(item.id)}
                      selected={pickedWorkId === item.id}
                      disabled={!live || busy}
                      onClick={() => clickWork(item)}
                      onPoint={(on) => setHoverId((current) => (on ? item.id : current === item.id ? null : current))}
                    />
                  </li>
                ))}
              </ul>
              <button
                type="button"
                className="btn btn-ghost relative z-[2] mt-2 px-2 py-1 text-xs"
                disabled={!live || busy}
                onClick={() => {
                  setCreateMilestoneId(column.id);
                  setCreating('work');
                }}
              >
                New work item here
              </button>
            </div>
          ))}
          <button
            type="button"
            className="min-h-36 rounded-2xl border border-dashed border-[#e8b07a] bg-white px-3 py-4 text-left text-sm font-semibold text-[#92400e] disabled:opacity-50"
            disabled={!live || busy}
            onClick={() => setCreating('milestone')}
          >
            New milestone
            <span className="mt-1 block text-xs font-normal text-[var(--muted)]">Adds a column for the work items it holds.</span>
          </button>
        </div>
      )}
      </div>
    </section>
  );
}

const LINE = { wait: '#b45309', pin: '#7c3aed' } as const;

function columnName(milestones: Milestone[], milestoneId: string) {
  if (!milestoneId) return 'no milestone';
  const milestone = milestones.find((item) => item.id === milestoneId);
  return milestone ? `${milestone.key}` : 'that milestone';
}

function WorkCard({
  item,
  workItems,
  knowledge,
  templates,
  links,
  status,
  selected,
  disabled,
  onClick,
  onPoint,
}: {
  item: WorkItem;
  workItems: WorkItem[];
  knowledge: KnowledgeItem[];
  templates: { typeId: string; name: string; category: string; useFor?: string }[];
  links: { workItemId: string; knowledgeItemId: string }[];
  status?: WorkStatus;
  selected: boolean;
  disabled: boolean;
  onClick: () => void;
  /** Somebody points at the card, or no longer does. */
  onPoint: (on: boolean) => void;
}) {
  const waits = (item.dependsOn ?? [])
    .map((id) => workItems.find((other) => other.id === id)?.key ?? id.slice(0, 8))
    .join(', ');
  const pins = links
    .filter((link) => link.workItemId === item.id)
    .map((link) => {
      const pinned = knowledge.find((entry) => entry.id === link.knowledgeItemId);
      if (!pinned) return 'knowledge';
      return `${pinned.key} · ${knowledgeKind(pinned.typeId, templates).category}`;
    })
    .join(', ');
  return (
    <button
      type="button"
      draggable
      disabled={disabled}
      aria-pressed={selected}
      data-work-id={item.id}
      className={`relative z-[2] w-full rounded-xl border bg-white px-3 py-2 text-left ${selected ? 'border-[#0b5f59] ring-2 ring-[#0b5f59]/30' : 'border-[#c9d4e3]'}`}
      onDragStart={(event) => event.dataTransfer.setData('text/work-item-id', item.id)}
      onClick={onClick}
      onMouseEnter={() => onPoint(true)}
      onMouseLeave={() => onPoint(false)}
      onFocus={() => onPoint(true)}
      onBlur={() => onPoint(false)}
    >
      <span className="block font-mono text-[11px] font-semibold text-[#b45309]">{item.key} · work item</span>
      <span className="mt-0.5 block text-sm font-semibold">{item.title}</span>
      {status ? (
        <span className="mt-1 flex items-center gap-1.5 text-[11px] text-[var(--ink-soft)]"><span aria-hidden="true" className={`h-2 w-2 shrink-0 rounded-full ${DOT[status.tone]}`} />{status.short}</span>
      ) : null}
      <span className={`mt-1 block text-[11px] ${waits ? 'text-amber-800' : 'text-[var(--muted)]'}`}>{waits ? `waits for ${waits}` : 'nothing blocks it'}</span>
      <span className={`block text-[11px] ${pins ? 'text-violet-800' : 'text-[var(--muted)]'}`}>{pins ? `pinned to ${pins}` : 'no knowledge pin'}</span>
    </button>
  );
}
