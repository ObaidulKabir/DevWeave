import { useEffect, useId, useLayoutEffect, useMemo, useRef, useState } from 'react';
import { apiFetch } from '../lib/api';
import { relationWords, useRelationPhrases, useRelationTypes, useTemplates } from '../lib/catalogue';
import { categoryRank, knowledgeKind } from '../lib/knowledgeKind';
import { isSpecific, optionKey, optionSentence, relationOptions, type RelationOption } from '../lib/relations';
import type { KnowledgeItem, Relationship } from '../lib/types';
import { useWorkspace } from '../workspace/WorkspaceContext';
import { KnowledgeKindMark } from './KnowledgeKindMark';

/**
 * The knowledge relation board: each column is a category and the cards in it are its knowledge items.
 * Click one item, then the other, then the sentence that is true. That writes the relationship immediately.
 */
export function KnowledgeRelationBoard({ onOpen }: { onOpen?: (id: string) => void }) {
  const { tenantId, project, live, busy, run, refresh, knowledge, relationships } = useWorkspace();
  const templates = useTemplates();
  const types = useRelationTypes();
  const phrases = useRelationPhrases();
  const [sourceId, setSourceId] = useState<string | null>(null);
  const [targetId, setTargetId] = useState<string | null>(null);
  const [showGeneral, setShowGeneral] = useState(false);
  const [note, setNote] = useState<string | null>(null);
  const [fullscreen, setFullscreen] = useState(false);
  const [lines, setLines] = useState<RelationLine[]>([]);
  const canvasRef = useRef<HTMLDivElement>(null);
  const markerId = useId().replace(/:/g, '');

  const active = relationships.filter((edge) => edge.status === 'Active');
  const source = knowledge.find((item) => item.id === sourceId) ?? null;
  const target = knowledge.find((item) => item.id === targetId) ?? null;

  const columns = useMemo(() => {
    const buckets = new Map<string, KnowledgeItem[]>();
    for (const item of knowledge) {
      const category = knowledgeKind(item.typeId, templates).category;
      buckets.set(category, [...(buckets.get(category) ?? []), item]);
    }
    return [...buckets.entries()]
      .sort(([left], [right]) => categoryRank(left) - categoryRank(right))
      .map(([category, items]) => ({
        category,
        accent: knowledgeKind(items[0]?.typeId, templates).accent,
        items: [...items].sort((a, b) => a.key.localeCompare(b.key, undefined, { numeric: true })),
      }));
  }, [knowledge, templates]);

  const options = useMemo(
    () => (source && target ? relationOptions(types, source, target, relationships) : []),
    [types, source, target, relationships],
  );
  const specific = options.filter((option) => isSpecific(option.type));
  const general = options.filter((option) => !isSpecific(option.type));
  const existing = source && target ? between(active, source.id, target.id) : [];
  const pairKey = existing.map((edge) => edge.id).join('|');
  const linked = active.filter(
    (edge) => knowledge.some((item) => item.id === edge.sourceItemId) && knowledge.some((item) => item.id === edge.targetItemId),
  );
  const linkedKey = linked.map((edge) => edge.id).join('|');
  const aligned = useRef('');

  useEffect(() => {
    setShowGeneral(false);
  }, [targetId]);

  useLayoutEffect(() => {
    const canvas = canvasRef.current;
    const draw = (align: boolean) => {
      if (!canvas || linked.length === 0) {
        setLines((current) => (current.length === 0 ? current : []));
        return;
      }
      const origin = canvas.getBoundingClientRect();
      const box = (id: string) => {
        const card = [...canvas.querySelectorAll<HTMLElement>('[data-knowledge-id]')].find((entry) => entry.dataset.knowledgeId === id);
        if (!card) return null;
        const rect = card.getBoundingClientRect();
        return {
          left: rect.left - origin.left,
          right: rect.right - origin.left,
          top: rect.top - origin.top,
          cx: rect.left - origin.left + rect.width / 2,
        };
      };
      const next = linked.flatMap((edge, index) => {
        const from = box(edge.sourceItemId);
        const to = box(edge.targetItemId);
        if (!from || !to) return [];
        const laneY = laneCenter(index);
        const x1 = from.cx;
        const y1 = from.top;
        const x2 = to.cx;
        const y2 = to.top;
        const chosen = !source || !target || between([edge], source.id, target.id).length > 0;
        return [
          {
            id: edge.id,
            d: relationCurve(x1, y1, x2, y2, laneY),
            phrase: edgePhrase(edge, phrases),
            sentence: lineSentence(edge, knowledge, phrases),
            x: (x1 + x2) / 2,
            y: laneY,
            emphasized: chosen,
            minX: Math.min(from.left, to.left),
            maxX: Math.max(from.right, to.right),
          },
        ];
      });
      setLines((current) => (sameLines(current, next) ? current : next));
      const scroller = canvas.parentElement;
      const alignKey = `${linkedKey}:${pairKey}`;
      if (!align || !scroller || aligned.current === alignKey || next.length === 0) return;
      aligned.current = alignKey;
      const shown = next.filter((line) => line.emphasized);
      const span = shown.length > 0 ? shown : next;
      reveal(scroller, Math.min(...span.map((line) => line.minX)), Math.max(...span.map((line) => line.maxX)));
    };
    draw(true);
    const frame = requestAnimationFrame(() => draw(false));
    const scroller = canvas?.parentElement;
    const onScroll = () => draw(false);
    scroller?.addEventListener('scroll', onScroll);
    window.addEventListener('resize', onScroll);
    return () => {
      cancelAnimationFrame(frame);
      scroller?.removeEventListener('scroll', onScroll);
      window.removeEventListener('resize', onScroll);
    };
  }, [linkedKey, pairKey, source, target, knowledge, phrases, fullscreen]);

  useEffect(() => {
    if (!fullscreen) return;
    const previousOverflow = document.body.style.overflow;
    document.body.style.overflow = 'hidden';
    const onKeyDown = (event: KeyboardEvent) => {
      if (event.key === 'Escape') setFullscreen(false);
    };
    window.addEventListener('keydown', onKeyDown);
    return () => {
      document.body.style.overflow = previousOverflow;
      window.removeEventListener('keydown', onKeyDown);
    };
  }, [fullscreen]);

  function clickItem(item: KnowledgeItem) {
    onOpen?.(item.id);
    if (!source || source.id === item.id) {
      if (source?.id === item.id) {
        setSourceId(null);
        setTargetId(null);
        setNote(null);
        return;
      }
      setSourceId(item.id);
      setTargetId(null);
      setNote(`${item.key} connects to… click the other knowledge item.`);
      return;
    }
    setTargetId(item.id);
    const recorded = between(active, source.id, item.id);
    setNote(
      recorded.length > 0
        ? `${source.key} and ${item.key} are already connected. The line between the cards is that relation.`
        : 'Choose the sentence that is true.',
    );
  }

  async function connect(option: RelationOption) {
    if (!tenantId || !project || !source || !target) return;
    const [from, to] = option.outgoing ? [source, target] : [target, source];
    const saved = await run(async () => {
      await apiFetch(`/tenants/${tenantId}/projects/${project.id}/relationships`, {
        method: 'POST',
        body: JSON.stringify({
          sourceItemId: from.id,
          targetItemId: to.id,
          relationTypeCode: option.type.code,
          rationale: null,
          details: null,
          replacesRelationshipId: null,
        }),
      });
      return true;
    });
    if (!saved) return;
    const { subject, words, object } = optionSentence(option, source, target);
    setNote(`${subject} ${words} ${object}.`);
    await refresh();
  }

  async function remove(edge: Relationship) {
    if (!tenantId) return;
    const saved = await run(async () => {
      await apiFetch(`/tenants/${tenantId}/relationships/${edge.id}/revoke`, {
        method: 'POST',
        body: JSON.stringify({ reason: null }),
      });
      return true;
    });
    if (!saved || !source || !target) return;
    setNote(`${source.key} is no longer connected to ${target.key} that way.`);
    await refresh();
  }

  return (
    <section
      className={
        fullscreen
          ? 'fixed inset-0 z-50 flex flex-col overflow-hidden bg-[var(--paper)] p-5'
          : 'panel rounded-2xl p-5'
      }
      aria-label="Knowledge relation board"
      role={fullscreen ? 'dialog' : 'region'}
      aria-modal={fullscreen ? true : undefined}
    >
      <div className="flex flex-wrap items-start justify-between gap-3">
        <div className="min-w-0">
          <p className="text-[11px] font-semibold uppercase tracking-[0.18em] text-[var(--signal)]">Relation board</p>
          <h3 className="font-display mt-1 text-lg font-bold">How the knowledge items fit together</h3>
        </div>
        <button type="button" className="btn btn-ghost px-3 py-1.5 text-xs" onClick={() => setFullscreen((value) => !value)}>
          {fullscreen ? 'Exit fullscreen' : 'Fullscreen'}
        </button>
      </div>
      <p className="mt-1 max-w-3xl text-sm text-[var(--muted)]">
        Each column is a category and the cards in it are its knowledge items. Click one item, then the one it connects to, then the sentence that is true. The connection is saved as you click.
        {fullscreen ? ' Press Esc to leave fullscreen.' : ''}
      </p>
      <p className="mt-2 text-sm text-[var(--muted)]">
        {source
          ? 'Teal is the item you started from. The other cards you can reach stay bright.'
          : 'Click a knowledge item, then the one it connects to.'}
      </p>
      {note ? <p className="mt-2 text-sm font-semibold text-[var(--ink)]">{note}</p> : null}

      {source && target ? (
        <div className="mt-3 space-y-3 rounded-2xl border border-[var(--line)] bg-white p-3" aria-label="How they connect">
          <p className="text-xs font-semibold">
            {source.key} and {target.key}
          </p>
          <div role="region" aria-label="Existing relations">
            <p className="text-[11px] font-semibold uppercase tracking-wide text-[#0b5f59]">Already connected</p>
            {existing.length === 0 ? (
              <p className="mt-1 text-sm text-[var(--muted)]">Not connected yet.</p>
            ) : (
              <ul className="mt-1 space-y-1">
                {existing.map((edge) => {
                  const sentence = pairSentence(edge, source, target, phrases);
                  return (
                    <li key={edge.id} className="flex flex-wrap items-center justify-between gap-2 rounded-xl border border-teal-200 bg-teal-50 px-3 py-2">
                      <p className="text-sm font-semibold text-teal-950">{sentence}</p>
                      <button
                        type="button"
                        className="btn btn-ghost px-2 py-1 text-xs"
                        disabled={!live || busy}
                        aria-label={`Remove: ${sentence}`}
                        onClick={() => void remove(edge)}
                      >
                        Remove
                      </button>
                    </li>
                  );
                })}
              </ul>
            )}
          </div>
          {specific.map((option) => (
            <SentenceButton key={optionKey(option)} option={option} source={source} target={target} disabled={!live || busy} onChoose={() => void connect(option)} />
          ))}
          {general.length === 0 ? null : showGeneral || (specific.length === 0 && existing.length === 0) ? (
            general.map((option) => (
              <SentenceButton key={optionKey(option)} option={option} source={source} target={target} disabled={!live || busy} onChoose={() => void connect(option)} />
            ))
          ) : (
            <button type="button" className="text-xs font-semibold text-[var(--signal)] hover:underline" onClick={() => setShowGeneral(true)}>
              More ways ({general.length})
            </button>
          )}
          {existing.length === 0 && options.length === 0 ? (
            <p className="text-xs text-[var(--muted)]">These two cannot be connected.</p>
          ) : null}
        </div>
      ) : null}

      {!live && knowledge.length === 0 ? (
        <p className="mt-4 text-sm text-[var(--muted)]">Sign in to connect the knowledge items.</p>
      ) : (
        <div className={fullscreen ? 'mt-4 min-h-0 flex-1 overflow-auto pb-1' : 'mt-4 overflow-x-auto pb-1'}>
          <div
            ref={canvasRef}
            className="relative flex min-h-full gap-3"
            style={linked.length > 0 ? { paddingTop: laneBandHeight(linked.length) } : undefined}
          >
          {columns.map((column) => (
            <div
              key={column.category}
              className={`min-w-56 shrink-0 rounded-2xl border border-[var(--line)] bg-white p-3 ${fullscreen ? 'min-h-full' : ''}`}
              style={{ borderTopWidth: 3, borderTopColor: column.accent }}
            >
              <div className="flex items-start justify-between gap-2">
                <h4 className="text-sm font-semibold">{column.category}</h4>
                <span className="text-xs text-[var(--muted)]">{column.items.length}</span>
              </div>
              <ul className="mt-2 space-y-2">
                {column.items.map((item) => {
                  const reachable = !source || types.length === 0 || item.id === source.id || relationOptions(types, source, item, relationships).length > 0 || between(active, source.id, item.id).length > 0;
                  return (
                    <li key={item.id}>
                      <button
                        type="button"
                        data-knowledge-id={item.id}
                        aria-pressed={item.id === sourceId || item.id === targetId}
                        onMouseDown={(event) => event.preventDefault()}
                        className={`w-full rounded-xl border bg-white px-3 py-2 text-left ${
                          item.id === sourceId
                            ? 'border-[#0b5f59] ring-2 ring-[#0b5f59]/30'
                            : item.id === targetId
                              ? 'border-[#b45309] ring-2 ring-[#b45309]/30'
                              : 'border-[#c9d4e3]'
                        } ${reachable ? '' : 'opacity-40'}`}
                        onClick={() => clickItem(item)}
                      >
                        <span className="font-mono text-[11px] text-[var(--muted)]">{item.key} · knowledge</span>
                        <span className="mt-1 block">
                          <KnowledgeKindMark typeId={item.typeId} templates={templates} />
                        </span>
                        <span className="mt-1 block text-sm font-semibold">{item.title}</span>
                        {active
                          .filter((edge) => edge.sourceItemId === item.id || edge.targetItemId === item.id)
                          .map((edge) => {
                            const withSelected = source && target && between([edge], source.id, target.id).length > 0;
                            return (
                              <span
                                key={edge.id}
                                className={`mt-1 block text-xs font-semibold text-[#0b5f59] ${withSelected ? 'rounded-lg bg-teal-50 px-2 py-1' : ''}`}
                              >
                                {connectionLine(edge, item, knowledge, phrases)}
                              </span>
                            );
                          })}
                      </button>
                    </li>
                  );
                })}
              </ul>
            </div>
          ))}
          {lines.length > 0 ? (
            <svg
              className="pointer-events-none absolute left-0 top-0 z-10 h-full w-full overflow-visible"
              role="img"
              aria-label={lines.map((line) => line.sentence).join('. ')}
            >
              <defs>
                <marker id={markerId} markerUnits="userSpaceOnUse" markerWidth="12" markerHeight="12" refX="10" refY="6" orient="auto">
                  <path d="M2 2 L9 6 L2 10" fill="none" stroke="#0f766e" strokeWidth="1.75" strokeLinecap="round" strokeLinejoin="round" />
                </marker>
              </defs>
              {[...lines].sort((left, right) => Number(left.emphasized) - Number(right.emphasized)).map((line) => {
                const chip = labelChip(line.phrase, line.x, line.y);
                return (
                  <g key={line.id}>
                    <path d={line.d} fill="none" stroke="#f4f7fb" strokeWidth={line.emphasized ? 7 : 5.5} strokeLinecap="round" strokeLinejoin="round" />
                    <path
                      d={line.d}
                      fill="none"
                      stroke={line.emphasized ? '#0b5f59' : '#0f766e'}
                      strokeWidth={line.emphasized ? 2.35 : 1.7}
                      strokeLinecap="round"
                      strokeLinejoin="round"
                      strokeOpacity={line.emphasized ? 1 : 0.45}
                      markerEnd={`url(#${markerId})`}
                    />
                    <g opacity={line.emphasized ? 1 : 0.55}>
                      <title>{line.sentence}</title>
                      <rect x={chip.x} y={chip.y} width={chip.width} height={chip.height} rx={11} fill="#f0fdfa" stroke={line.emphasized ? '#0f766e' : '#99f6e4'} />
                      <text
                        x={line.x}
                        y={line.y}
                        textAnchor="middle"
                        dominantBaseline="central"
                        fill="#0f766e"
                        fontFamily="Sora, system-ui, sans-serif"
                        fontSize={11}
                        fontWeight={700}
                      >
                        {line.phrase}
                      </text>
                    </g>
                  </g>
                );
              })}
            </svg>
          ) : null}
          </div>
        </div>
      )}
    </section>
  );
}

function SentenceButton({
  option,
  source,
  target,
  disabled,
  onChoose,
}: {
  option: RelationOption;
  source: KnowledgeItem;
  target: KnowledgeItem;
  disabled: boolean;
  onChoose: () => void;
}) {
  const { subject, words, object } = optionSentence(option, source, target);
  return (
    <button type="button" className="btn btn-primary px-2 py-1 text-xs" disabled={disabled} onClick={onChoose}>
      {subject} {words} {object}
    </button>
  );
}

interface RelationLine {
  id: string;
  d: string;
  phrase: string;
  sentence: string;
  x: number;
  y: number;
  emphasized: boolean;
  minX: number;
  maxX: number;
}

function sameLines(current: RelationLine[], next: RelationLine[]): boolean {
  return current.length === next.length && current.every((line, index) => {
    const other = next[index];
    return line.id === other.id && line.d === other.d && line.phrase === other.phrase && line.sentence === other.sentence && line.emphasized === other.emphasized;
  });
}

function reveal(scroller: HTMLElement, minX: number, maxX: number) {
  const view = scroller.clientWidth;
  if (view <= 0) return;
  const pad = 28;
  const span = maxX - minX;
  const left = span + pad * 2 <= view ? Math.max(0, minX - pad) : Math.max(0, minX + span / 2 - view / 2);
  if (Math.abs(scroller.scrollLeft - left) > 2) scroller.scrollLeft = left;
}

const LANE_TOP = 16;
const LANE_PITCH = 36;

function laneCenter(index: number) {
  return LANE_TOP + index * LANE_PITCH + LANE_PITCH / 2;
}

function laneBandHeight(count: number) {
  return LANE_TOP + count * LANE_PITCH + 12;
}

function labelChip(phrase: string, x: number, y: number) {
  const width = Math.max(48, phrase.length * 6.7 + 22);
  const height = 22;
  return { x: x - width / 2, y: y - height / 2, width, height };
}

/**
 * Rounded run above the cards: up from the source, across its own lane, down to the target.
 * A short span falls back to a single curve so the corners never cross.
 */
function relationCurve(x1: number, y1: number, x2: number, y2: number, laneY: number) {
  const gap = Math.abs(x2 - x1);
  const rise = Math.min(Math.abs(y1 - laneY), Math.abs(y2 - laneY));
  const radius = Math.min(14, gap / 2 - 0.5, rise / 2 - 0.5);
  if (!(radius >= 6)) {
    return `M ${x1} ${y1} C ${x1} ${laneY}, ${x2} ${laneY}, ${x2} ${y2}`;
  }
  const sign = x2 >= x1 ? 1 : -1;
  const yIn = laneY + (y1 > laneY ? radius : -radius);
  const yOut = laneY + (y2 > laneY ? radius : -radius);
  const sweepIn = (y1 > laneY) === (sign > 0) ? 1 : 0;
  const sweepOut = (y2 > laneY) === (sign > 0) ? 1 : 0;
  return [
    `M ${x1} ${y1}`,
    `L ${x1} ${yIn}`,
    `A ${radius} ${radius} 0 0 ${sweepIn} ${x1 + sign * radius} ${laneY}`,
    `L ${x2 - sign * radius} ${laneY}`,
    `A ${radius} ${radius} 0 0 ${sweepOut} ${x2} ${yOut}`,
    `L ${x2} ${y2}`,
  ].join(' ');
}

function edgePhrase(edge: Relationship, phrases: Map<string, { phrase: string; inversePhrase: string | null }>): string {
  return phrases.get(edge.relationTypeCode)?.phrase ?? relationWords(edge.relationTypeCode);
}

function between(edges: Relationship[], left: string, right: string): Relationship[] {
  return edges.filter(
    (edge) =>
      (edge.sourceItemId === left && edge.targetItemId === right) ||
      (edge.sourceItemId === right && edge.targetItemId === left),
  );
}

function connectionLine(
  edge: Relationship,
  item: KnowledgeItem,
  knowledge: KnowledgeItem[],
  phrases: Map<string, { phrase: string; inversePhrase: string | null }>,
): string {
  const otherId = edge.sourceItemId === item.id ? edge.targetItemId : edge.sourceItemId;
  const other = knowledge.find((entry) => entry.id === otherId);
  const key = other?.key ?? otherId.slice(0, 8);
  const known = phrases.get(edge.relationTypeCode);
  const phrase = known?.phrase ?? relationWords(edge.relationTypeCode);
  if (edge.sourceItemId === item.id) return `${phrase} ${key}`;
  if (known?.inversePhrase) return `${known.inversePhrase} ${key}`;
  return `${key} ${phrase} this`;
}

function lineSentence(
  edge: Relationship,
  knowledge: KnowledgeItem[],
  phrases: Map<string, { phrase: string; inversePhrase: string | null }>,
): string {
  const from = knowledge.find((item) => item.id === edge.sourceItemId);
  const to = knowledge.find((item) => item.id === edge.targetItemId);
  const phrase = edgePhrase(edge, phrases);
  if (!from || !to) return phrase;
  return `${from.title} ${phrase} ${to.title}`;
}

function pairSentence(
  edge: Relationship,
  source: KnowledgeItem,
  target: KnowledgeItem,
  phrases: Map<string, { phrase: string; inversePhrase: string | null }>,
): string {
  const outgoing = edge.sourceItemId === source.id;
  const known = phrases.get(edge.relationTypeCode);
  const phrase = known?.phrase ?? relationWords(edge.relationTypeCode);
  if (outgoing) return `${source.title} ${phrase} ${target.title}`;
  if (known?.inversePhrase) return `${source.title} ${known.inversePhrase} ${target.title}`;
  return `${target.title} ${phrase} ${source.title}`;
}
