import { useCallback, useEffect, useLayoutEffect, useMemo, useRef, useState, type CSSProperties, type ReactNode } from 'react';
import { apiFetch } from '../lib/api';
import { relationWords, useRelationPhrases, useRelationTypes, useTemplates } from '../lib/catalogue';
import { categoryRank, knowledgeKind } from '../lib/knowledgeKind';
import { gapWidth, planRoutes, routeLines, type Box, type RoutedLine } from '../lib/relationRoutes';
import { isSpecific, optionKey, optionSentence, relationOptions, type RelationOption } from '../lib/relations';
import type { KnowledgeItem, Relationship } from '../lib/types';
import { useWorkspace } from '../workspace/WorkspaceContext';

/**
 * The knowledge relation board: each column is a category and the cards in it are its knowledge items.
 * Click one item, then the other, then the sentence that is true. That writes the relationship immediately.
 * Each saved relation is a line from the side of one card to the side of the other, coloured by what it says.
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
  const [lines, setLines] = useState<RoutedLine[]>([]);
  const [pointedAt, pointAt] = useSettledHover();
  const hoverItem = pointedAt?.kind === 'item' ? pointedAt.id : null;
  const hoverEdge = pointedAt?.kind === 'edge' ? pointedAt.id : null;
  const [hoverGroup, setHoverGroup] = useState<string | null>(null);
  const [pinnedGroup, setPinnedGroup] = useState<string | null>(null);
  const [zoom, setZoom] = useState(1);
  const [fitting, setFitting] = useState(true);
  const [frame, setFrame] = useState({ viewWidth: 0, viewHeight: 0, boardWidth: 0, boardHeight: 0 });
  const fitPasses = useRef(0);
  const canvasRef = useRef<HTMLDivElement>(null);
  const scrollerRef = useRef<HTMLDivElement>(null);
  const viewportRef = useRef<HTMLDivElement>(null);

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
  const linked = active.filter(
    (edge) => knowledge.some((item) => item.id === edge.sourceItemId) && knowledge.some((item) => item.id === edge.targetItemId),
  );
  const linkedKey = linked.map((edge) => `${edge.id}:${edge.sourceItemId}:${edge.targetItemId}:${edge.relationTypeCode}`).join('|');
  const columnKey = columns.map((column) => column.items.map((item) => item.id).join(',')).join('|');

  const colours = useMemo(() => relationColours(linked), [linkedKey]);
  const legend = useMemo(() => {
    const entries = new Map<string, { group: string; colour: string; label: string; count: number }>();
    for (const edge of linked) {
      const { group, colour } = colours.get(edge.relationTypeCode) ?? { group: OTHER_GROUP, colour: OTHER_LINE };
      const label = group === OTHER_GROUP ? 'other relations' : edgePhrase(edge, phrases);
      const entry = entries.get(group) ?? { group, colour, label, count: 0 };
      entry.count += 1;
      entries.set(group, entry);
    }
    return [...entries.values()].sort((a, b) => Number(a.group === OTHER_GROUP) - Number(b.group === OTHER_GROUP));
  }, [linkedKey, colours, phrases]);

  const plan = useMemo(() => {
    const columnOf = new Map<string, number>();
    columns.forEach((column, index) => column.items.forEach((item) => columnOf.set(item.id, index)));
    return planRoutes(
      linked.map((edge) => ({ id: edge.id, sourceId: edge.sourceItemId, targetId: edge.targetItemId })),
      (id) => columnOf.get(id),
      columns.length,
    );
  }, [linkedKey, columnKey]);

  useEffect(() => {
    setShowGeneral(false);
  }, [targetId]);

  useLayoutEffect(() => {
    const canvas = canvasRef.current;
    if (!canvas) return;
    let stopped = false;
    const draw = () => {
      if (stopped) return;
      if (plan.edges.length === 0) {
        setLines((current) => (current.length === 0 ? current : []));
        return;
      }
      // The lines are drawn inside the board, so measure in its own units: fullscreen may scale it.
      const origin = canvas.getBoundingClientRect();
      const unit = canvas.offsetWidth > 0 && origin.width > 0 ? origin.width / canvas.offsetWidth : 1;
      const place = (element: Element): Box => {
        const rect = element.getBoundingClientRect();
        return {
          left: (rect.left - origin.left) / unit,
          right: (rect.right - origin.left) / unit,
          top: (rect.top - origin.top) / unit,
          bottom: (rect.bottom - origin.top) / unit,
        };
      };
      const cards = new Map<string, Box>();
      canvas.querySelectorAll<HTMLElement>('[data-knowledge-id]').forEach((card) => cards.set(card.dataset.knowledgeId!, place(card)));
      const gaps = new Map<number, { left: number; right: number }>();
      canvas.querySelectorAll<HTMLElement>('[data-gap]').forEach((gap) => gaps.set(Number(gap.dataset.gap), place(gap)));
      const next = routeLines(plan, { cards, gaps, laneY: (lane) => laneY(lane, plan.lanes) });
      setLines((current) => (sameLines(current, next) ? current : next));
    };
    draw();
    const frame = requestAnimationFrame(draw);
    let observer: ResizeObserver | undefined;
    if (typeof ResizeObserver !== 'undefined') {
      observer = new ResizeObserver(() => draw());
      observer.observe(canvas);
      canvas.querySelectorAll('[data-column]').forEach((column) => observer!.observe(column));
    }
    void document.fonts?.ready.then(draw);
    return () => {
      stopped = true;
      cancelAnimationFrame(frame);
      observer?.disconnect();
    };
  }, [plan, phrases, templates, fullscreen]);

  useEffect(() => {
    const canvas = canvasRef.current;
    const scroller = scrollerRef.current;
    if (!canvas || !scroller || !sourceId || !targetId) return;
    const view = scroller.getBoundingClientRect();
    const edges = [sourceId, targetId].flatMap((id) => {
      const card = [...canvas.querySelectorAll<HTMLElement>('[data-knowledge-id]')].find((entry) => entry.dataset.knowledgeId === id);
      if (!card) return [];
      const rect = card.getBoundingClientRect();
      return [rect.left - view.left + scroller.scrollLeft, rect.right - view.left + scroller.scrollLeft];
    });
    if (edges.length > 0) reveal(scroller, Math.min(...edges), Math.max(...edges));
  }, [sourceId, targetId]);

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

  // Fullscreen: the room the graph has, and the board's own size, so it can be scaled to fit. The room is read from
  // the frame around the scroller, which scrollbars coming and going cannot change, so fitting never feeds on itself.
  useLayoutEffect(() => {
    const viewport = viewportRef.current;
    const canvas = canvasRef.current;
    if (!fullscreen || !viewport || !canvas) return;
    const measure = () => {
      const next = {
        viewWidth: Math.max(0, viewport.clientWidth - FRAME_PAD * 2),
        viewHeight: Math.max(0, viewport.clientHeight - FRAME_PAD * 2),
        boardWidth: canvas.offsetWidth,
        boardHeight: canvas.offsetHeight,
      };
      setFrame((current) =>
        current.viewWidth === next.viewWidth && current.viewHeight === next.viewHeight && current.boardWidth === next.boardWidth && current.boardHeight === next.boardHeight
          ? current
          : next,
      );
    };
    measure();
    if (typeof ResizeObserver === 'undefined') return;
    const observer = new ResizeObserver(measure);
    observer.observe(viewport);
    observer.observe(canvas);
    return () => observer.disconnect();
  }, [fullscreen]);

  // Fit: a few passes, because scaling changes how wide the columns are and so how tall the cards are.
  useEffect(() => {
    fitPasses.current = 0;
  }, [fullscreen, fitting, frame.viewWidth, frame.viewHeight, columnKey, plan]);

  // The board is never narrower than its columns at their narrowest plus the gaps between them.
  const narrowest = columns.length * COLUMN_MIN_WIDTH + plan.gapTracks.slice(1).reduce((sum, tracks, index) => sum + (index + 1 < columns.length || tracks > 0 ? gapWidth(tracks) : 0), 0);

  useEffect(() => {
    if (!fullscreen || !fitting || fitPasses.current >= 8) return;
    const { viewWidth, viewHeight, boardHeight } = frame;
    if (viewWidth <= 0 || viewHeight <= 0 || boardHeight <= 0) return;
    const next = clampZoom(Math.floor(Math.min(viewHeight / boardHeight, viewWidth / Math.max(1, narrowest), MAX_FIT) * 100) / 100, MAX_FIT);
    // After the first few passes only shrink, so a board whose height changes with its width still settles.
    if (next === zoom || (fitPasses.current >= 3 && next > zoom)) return;
    fitPasses.current += 1;
    setZoom(next);
  }, [frame, fullscreen, fitting, zoom, narrowest]);

  // Whether the scaled board is inside the frame; Fit hides the scrollbars only then (a huge board at the smallest zoom still scrolls).
  const fitsView = Math.floor(frame.boardWidth * zoom) <= frame.viewWidth + 1 && Math.floor(frame.boardHeight * zoom) <= frame.viewHeight + 1;

  function zoomTo(value: number) {
    setFitting(false);
    setZoom(clampZoom(value, MAX_ZOOM));
  }

  function toggleFullscreen() {
    setFullscreen((value) => !value);
    setFitting(true);
  }

  const groupOf = (edge: Relationship) => colours.get(edge.relationTypeCode)?.group ?? OTHER_GROUP;
  const colourOf = (edge: Relationship) => colours.get(edge.relationTypeCode)?.colour ?? OTHER_LINE;
  const touching = (id: string) => linked.filter((edge) => edge.sourceItemId === id || edge.targetItemId === id);

  // The lines in focus: what the pointer is on, then a chosen colour, then the chosen cards. Null leaves every line as it is.
  const hovered = hoverEdge
    ? linked.filter((edge) => edge.id === hoverEdge)
    : hoverItem
      ? touching(hoverItem)
      : hoverGroup
        ? linked.filter((edge) => groupOf(edge) === hoverGroup)
        : pinnedGroup
          ? linked.filter((edge) => groupOf(edge) === pinnedGroup)
          : null;
  const focusEdges = hovered ?? (source && target ? existing : source ? touching(source.id) : null);
  const focus = focusEdges ? new Set(focusEdges.map((edge) => edge.id)) : null;
  const lit = hovered
    ? new Set([...hovered.flatMap((edge) => [edge.sourceItemId, edge.targetItemId]), ...(hoverItem ? [hoverItem] : [])])
    : null;
  // Pointing at a card or a line only brings its lines forward; fading the other cards is kept for a chosen colour,
  // so moving the pointer across the board never flashes the whole of it.
  const fadeOthers = !pointedAt && (hoverGroup !== null || pinnedGroup !== null);
  const edgeById = new Map(linked.map((edge) => [edge.id, edge]));
  const drawn = lines.filter((line) => edgeById.has(line.id));
  const ordered = [...drawn].sort((a, b) => Number(focus?.has(a.id) ?? false) - Number(focus?.has(b.id) ?? false));
  const labels = focus
    ? placeLabels(
        drawn
          .filter((line) => focus.has(line.id))
          .map((line) => {
            const edge = edgeById.get(line.id)!;
            return { id: line.id, x: line.label.x, y: line.label.y, text: edgePhrase(edge, phrases), colour: colourOf(edge) };
          }),
      )
    : [];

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
    choosePair(source, item);
  }

  function choosePair(from: KnowledgeItem, to: KnowledgeItem) {
    setSourceId(from.id);
    setTargetId(to.id);
    const recorded = between(active, from.id, to.id);
    setNote(
      recorded.length > 0
        ? `${from.key} and ${to.key} are already connected. The line between the cards is that relation.`
        : 'Choose the sentence that is true.',
    );
  }

  function clickLine(edge: Relationship) {
    const from = knowledge.find((item) => item.id === edge.sourceItemId);
    const to = knowledge.find((item) => item.id === edge.targetItemId);
    if (from && to) choosePair(from, to);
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

  const pairPanel =
    source && target ? (
      <div className="space-y-3 rounded-2xl border border-[var(--line)] bg-white p-3" aria-label="How they connect">
        <div className="flex items-start justify-between gap-2">
          <p className="text-xs font-semibold">
            {source.key} and {target.key}
          </p>
          <button
            type="button"
            className="-m-1 rounded-md px-1.5 text-base leading-none text-[var(--muted)] hover:bg-[var(--paper)] hover:text-[var(--ink)]"
            aria-label="Close"
            onClick={() => {
              setSourceId(null);
              setTargetId(null);
              setNote(null);
            }}
          >
            ×
          </button>
        </div>
        <div role="region" aria-label="Existing relations">
          <p className="text-[11px] font-semibold uppercase tracking-wide text-[#0b5f59]">Already connected</p>
          {existing.length === 0 ? (
            <p className="mt-1 text-sm text-[var(--muted)]">Not connected yet.</p>
          ) : (
            <ul className="mt-1 space-y-1">
              {existing.map((edge) => {
                const sentence = pairSentence(edge, source, target, phrases);
                return (
                  <li key={edge.id} className="flex flex-wrap items-center justify-between gap-2 rounded-xl border border-[var(--line)] bg-[var(--paper)] px-3 py-2">
                    <p className="flex items-center gap-2 text-sm font-semibold text-[var(--ink)]">
                      <LineSwatch colour={colourOf(edge)} />
                      {sentence}
                    </p>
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
        {existing.length === 0 && options.length === 0 ? <p className="text-xs text-[var(--muted)]">These two cannot be connected.</p> : null}
      </div>
    ) : null;

  const legendChips = legend.map((entry) => (
    <button
      key={entry.group}
      type="button"
      aria-pressed={pinnedGroup === entry.group}
      title={pinnedGroup === entry.group ? 'Show every line again' : `Show only the lines that say “${entry.label}”`}
      className={`inline-flex items-center gap-1.5 rounded-full border px-2.5 py-1 text-xs font-semibold text-[var(--ink)] transition-colors ${
        pinnedGroup === entry.group ? 'border-[var(--ink)] bg-white shadow-sm' : 'border-[var(--line)] bg-white/70 hover:bg-white'
      }`}
      onMouseEnter={() => setHoverGroup(entry.group)}
      onMouseLeave={() => setHoverGroup(null)}
      onFocus={() => setHoverGroup(entry.group)}
      onBlur={() => setHoverGroup(null)}
      onClick={() => setPinnedGroup((current) => (current === entry.group ? null : entry.group))}
    >
      <LineSwatch colour={entry.colour} />
      {entry.label}
      <span className="font-medium text-[var(--muted)]">{entry.count}</span>
    </button>
  ));

  const boardStyle: CSSProperties = fullscreen
    ? {
        position: 'absolute',
        left: FRAME_PAD,
        top: FRAME_PAD,
        width: Math.max(narrowest, frame.viewWidth / zoom),
        transform: `scale(${zoom})`,
        transformOrigin: '0 0',
        paddingTop: plan.lanes > 0 ? laneBandHeight(plan.lanes) : undefined,
      }
    : { paddingTop: plan.lanes > 0 ? laneBandHeight(plan.lanes) : undefined };

  return (
    <section
      className={
        fullscreen
          ? 'fixed inset-0 z-50 flex flex-col overflow-hidden bg-[var(--paper)]'
          : 'panel rounded-2xl p-5'
      }
      aria-label="Knowledge relation board"
      role={fullscreen ? 'dialog' : 'region'}
      aria-modal={fullscreen ? true : undefined}
    >
      {fullscreen ? (
        <div className="border-b border-[var(--line)] bg-white/95 px-4 py-2">
          <div className="flex flex-wrap items-center gap-x-3 gap-y-2">
            <h3 className="font-display shrink-0 text-sm font-bold">How the knowledge items fit together</h3>
            {legendChips.length > 0 ? (
              <div className="flex min-w-0 flex-wrap items-center gap-1.5" role="group" aria-label="Relation lines">
                {legendChips}
              </div>
            ) : null}
            <div className="ml-auto flex shrink-0 items-center gap-2">
              <div className="flex items-center overflow-hidden rounded-lg border border-[var(--line)] bg-white text-xs font-semibold" role="group" aria-label="Zoom">
                <button type="button" className="px-2.5 py-1.5 hover:bg-[var(--paper)]" aria-label="Zoom out" onClick={() => zoomTo(zoom / ZOOM_STEP)}>
                  −
                </button>
                <button
                  type="button"
                  className="min-w-14 border-x border-[var(--line)] px-2 py-1.5 tabular-nums hover:bg-[var(--paper)]"
                  title="Actual size"
                  aria-label={`Zoom ${Math.round(zoom * 100)} percent. Show at actual size`}
                  onClick={() => zoomTo(1)}
                >
                  {Math.round(zoom * 100)}%
                </button>
                <button type="button" className="px-2.5 py-1.5 hover:bg-[var(--paper)]" aria-label="Zoom in" onClick={() => zoomTo(zoom * ZOOM_STEP)}>
                  +
                </button>
              </div>
              <button
                type="button"
                className={`btn px-3 py-1.5 text-xs ${fitting ? 'btn-primary' : 'btn-ghost'}`}
                aria-pressed={fitting}
                title="Scale the graph to fit the window"
                onClick={() => setFitting(true)}
              >
                Fit
              </button>
              <button type="button" className="btn btn-ghost px-3 py-1.5 text-xs" title="Leave fullscreen (Esc)" onClick={toggleFullscreen}>
                Exit fullscreen
              </button>
            </div>
          </div>
          {note ? <p className="mt-1.5 truncate text-xs font-semibold text-[var(--ink)]">{note}</p> : null}
        </div>
      ) : (
        <>
          <div className="flex flex-wrap items-start justify-between gap-3">
            <div className="min-w-0">
              <p className="text-[11px] font-semibold uppercase tracking-[0.18em] text-[var(--signal)]">Relation board</p>
              <h3 className="font-display mt-1 text-lg font-bold">How the knowledge items fit together</h3>
            </div>
            <button type="button" className="btn btn-ghost px-3 py-1.5 text-xs" onClick={toggleFullscreen}>
              Fullscreen
            </button>
          </div>
          <p className="mt-1 max-w-3xl text-sm text-[var(--muted)]">
            Each column is a category and the cards in it are its knowledge items. Click one item, then the one it connects to, then the sentence that is true. The connection is saved as you click.
          </p>
          <p className="mt-2 text-sm text-[var(--muted)]">
            {source
              ? 'Teal is the item you started from. The other cards you can reach stay bright.'
              : 'Click a knowledge item, then the one it connects to.'}
          </p>
          {note ? <p className="mt-2 text-sm font-semibold text-[var(--ink)]">{note}</p> : null}
          {pairPanel ? <div className="mt-3">{pairPanel}</div> : null}
          {legendChips.length > 0 ? (
            <div className="mt-4 flex flex-wrap items-center gap-1.5" role="group" aria-label="Relation lines">
              <span className="mr-1 text-[11px] font-semibold uppercase tracking-wide text-[var(--muted)]">Lines</span>
              {legendChips}
              <span className="ml-1 text-xs text-[var(--muted)]">Point at a card or a line to read it. Click a line to open both items.</span>
            </div>
          ) : null}
        </>
      )}

      {!live && knowledge.length === 0 ? (
        <p className={fullscreen ? 'p-5 text-sm text-[var(--muted)]' : 'mt-4 text-sm text-[var(--muted)]'}>Sign in to connect the knowledge items.</p>
      ) : (
        <div ref={viewportRef} className={fullscreen ? 'relative min-h-0 flex-1' : 'relative'}>
        <div
          ref={scrollerRef}
          className={fullscreen ? `absolute inset-0 ${fitting && fitsView ? 'overflow-hidden' : 'overflow-auto'}` : 'mt-3 overflow-x-auto pb-2'}
        >
          <div
            className={fullscreen ? 'relative' : 'contents'}
            style={fullscreen ? { width: Math.floor(frame.boardWidth * zoom) + FRAME_PAD * 2, height: Math.floor(frame.boardHeight * zoom) + FRAME_PAD * 2 } : undefined}
          >
          <div
            ref={canvasRef}
            className={fullscreen ? 'flex items-start' : 'relative flex min-h-full min-w-full items-start'}
            style={boardStyle}
          >
            {columns.map((column, index) => (
              <ColumnWithGap key={column.category} gap={index === 0 ? null : index} tracks={plan.gapTracks[index] ?? 0}>
                <div
                  data-column={index}
                  className="min-w-60 max-w-80 flex-1 basis-60 rounded-2xl border border-[var(--line)] bg-[#f8fafc]/90 p-2.5"
                  style={{ borderTopWidth: 3, borderTopColor: column.accent }}
                >
                  <div className="flex items-center justify-between gap-2 px-1 pt-0.5">
                    <h4 className="flex min-w-0 items-center gap-2 text-sm font-semibold">
                      <span className="h-2 w-2 shrink-0 rounded-full" style={{ backgroundColor: column.accent }} aria-hidden="true" />
                      <span className="truncate">{column.category}</span>
                    </h4>
                    <span className="rounded-full border border-[var(--line)] bg-white px-2 py-px text-[11px] font-semibold text-[var(--muted)]">
                      {column.items.length}
                    </span>
                  </div>
                  <ul className="mt-2.5 space-y-2.5">
                    {column.items.map((item) => {
                      const reachable = !source || types.length === 0 || item.id === source.id || relationOptions(types, source, item, relationships).length > 0 || between(active, source.id, item.id).length > 0;
                      const faded = source ? !reachable : fadeOthers && lit ? !lit.has(item.id) : false;
                      const kind = knowledgeKind(item.typeId, templates);
                      const own = active.filter((edge) => edge.sourceItemId === item.id || edge.targetItemId === item.id);
                      const chosen = item.id === sourceId || item.id === targetId;
                      return (
                        <li key={item.id}>
                          <button
                            type="button"
                            data-knowledge-id={item.id}
                            aria-pressed={chosen}
                            onMouseDown={(event) => event.preventDefault()}
                            onMouseEnter={() => pointAt({ kind: 'item', id: item.id })}
                            onMouseLeave={() => pointAt(null)}
                            onFocus={() => pointAt({ kind: 'item', id: item.id }, true)}
                            onBlur={() => pointAt(null, true)}
                            className={`block w-full rounded-xl border bg-white px-3 py-2.5 text-left shadow-[0_1px_2px_rgba(11,19,32,0.06)] transition-[opacity,box-shadow,border-color] duration-150 hover:shadow-[0_4px_14px_rgba(11,19,32,0.10)] ${
                              item.id === sourceId
                                ? 'border-[#0b5f59] ring-2 ring-[#0b5f59]/30'
                                : item.id === targetId
                                  ? 'border-[#b45309] ring-2 ring-[#b45309]/30'
                                  : lit?.has(item.id)
                                    ? 'border-[#8a9bb2]'
                                    : 'border-[#d5deea]'
                            } ${faded ? (source ? 'opacity-40' : 'opacity-55') : ''}`}
                            style={{ borderLeftWidth: 4, borderLeftColor: chosen ? undefined : kind.accent }}
                            onClick={() => clickItem(item)}
                          >
                            <span className="flex items-baseline justify-between gap-2">
                              <span className="min-w-0 truncate font-mono text-[11px] font-medium text-[var(--muted)]" title={item.key}>
                                {item.key}
                              </span>
                              <span className="max-w-[55%] shrink-0 truncate text-[10px] font-semibold uppercase tracking-wide text-[var(--muted)]" title={kind.useFor ?? kind.name}>
                                {kind.name}
                              </span>
                            </span>
                            <span className="mt-1 block text-sm font-semibold leading-snug text-[var(--ink)]">{item.title}</span>
                            {own.length > 0 ? (
                              <span className="mt-2 block space-y-0.5 border-t border-dashed border-[#d5deea] pt-1.5">
                                {own.map((edge) => (
                                  <span
                                    key={edge.id}
                                    title={lineSentence(edge, knowledge, phrases)}
                                    className={`-mx-1.5 flex items-center gap-1.5 rounded-md px-1.5 py-0.5 text-xs ${
                                      focus?.has(edge.id) ? 'bg-[#eef2f7] font-semibold text-[var(--ink)]' : 'text-[var(--ink-soft)]'
                                    }`}
                                  >
                                    <LineSwatch colour={colourOf(edge)} incoming={edge.sourceItemId !== item.id} />
                                    <span className="min-w-0 truncate">{connectionLine(edge, item, knowledge, phrases)}</span>
                                  </span>
                                ))}
                              </span>
                            ) : null}
                          </button>
                        </li>
                      );
                    })}
                  </ul>
                </div>
              </ColumnWithGap>
            ))}
            {(plan.gapTracks[columns.length] ?? 0) > 0 ? (
              <div data-gap={columns.length} className="shrink-0 self-stretch" style={{ width: gapWidth(plan.gapTracks[columns.length]) }} aria-hidden="true" />
            ) : null}
            {drawn.length > 0 ? (
              <svg
                className="pointer-events-none absolute left-0 top-0 z-10 h-full w-full overflow-visible"
                role="img"
                aria-label={drawn.map((line) => lineSentence(edgeById.get(line.id)!, knowledge, phrases)).join('. ')}
              >
                {ordered.map((line) => {
                  const edge = edgeById.get(line.id)!;
                  const colour = colourOf(edge);
                  const state = !focus ? 'rest' : focus.has(line.id) ? 'focus' : 'dim';
                  return (
                    <g key={line.id} opacity={state === 'dim' ? 0.22 : 1} style={{ transition: 'opacity 150ms' }}>
                      <path d={line.d} fill="none" stroke="#ffffff" strokeWidth={state === 'focus' ? 7 : 6} strokeLinejoin="round" />
                      <path d={line.d} fill="none" stroke={colour} strokeWidth={state === 'focus' ? 2.75 : 2} strokeLinejoin="round" />
                      <circle cx={line.start.x} cy={line.start.y} r={3.25} fill="#ffffff" stroke={colour} strokeWidth={2} />
                      <path d={arrowHead(line.end)} fill={colour} stroke="#ffffff" strokeWidth={1} strokeLinejoin="round" />
                      <path
                        d={line.d}
                        fill="none"
                        stroke="transparent"
                        strokeWidth={14}
                        style={{ pointerEvents: 'stroke', cursor: 'pointer' }}
                        onMouseEnter={() => pointAt({ kind: 'edge', id: line.id })}
                        onMouseLeave={() => pointAt(null)}
                        onClick={() => clickLine(edge)}
                      >
                        <title>{lineSentence(edge, knowledge, phrases)}</title>
                      </path>
                    </g>
                  );
                })}
                {labels.map((label) => (
                  <g key={label.id}>
                    <rect
                      x={label.x - label.width / 2}
                      y={label.y - CHIP_HEIGHT / 2}
                      width={label.width}
                      height={CHIP_HEIGHT}
                      rx={CHIP_HEIGHT / 2}
                      fill="#ffffff"
                      stroke={label.colour}
                      strokeWidth={1.75}
                      style={{ filter: 'drop-shadow(0 1px 2px rgba(11,19,32,0.14))' }}
                    />
                    <text
                      x={label.x}
                      y={label.y}
                      textAnchor="middle"
                      dominantBaseline="central"
                      fill="#0b1320"
                      fontFamily="Sora, system-ui, sans-serif"
                      fontSize={10.5}
                      fontWeight={600}
                    >
                      {label.text}
                    </text>
                  </g>
                ))}
              </svg>
            ) : null}
            </div>
          </div>
        </div>
        {fullscreen && pairPanel ? (
          <div className="absolute right-4 top-4 z-30 max-h-[calc(100%-2rem)] w-[min(26rem,calc(100%-2rem))] overflow-y-auto rounded-2xl shadow-[0_12px_40px_rgba(11,19,32,0.18)]">
            {pairPanel}
          </div>
        ) : null}
        </div>
      )}
    </section>
  );
}

type PointedAt = { kind: 'item' | 'edge'; id: string } | null;

/** How long the pointer rests on a card or line before its lines come forward, and how long they stay after it leaves. */
const SETTLE_MS = 90;
const LINGER_MS = 220;

/**
 * What the pointer is on, changed only once it settles: a card's lines come forward after a short rest, and stay
 * while the pointer crosses a gap or a line on its way to the next card, so sweeping across the board does not flash.
 * Keyboard focus passes `now` to change at once.
 */
function useSettledHover(): [PointedAt, (next: PointedAt, now?: boolean) => void] {
  const [pointedAt, setPointedAt] = useState<PointedAt>(null);
  const timer = useRef<number | undefined>(undefined);
  const point = useCallback((next: PointedAt, now = false) => {
    window.clearTimeout(timer.current);
    if (now) {
      setPointedAt(next);
      return;
    }
    timer.current = window.setTimeout(() => setPointedAt(next), next ? SETTLE_MS : LINGER_MS);
  }, []);
  useEffect(() => () => window.clearTimeout(timer.current), []);
  return [pointedAt, point];
}

/** A column, with the gap on its left that the lines beside it run down. */
function ColumnWithGap({ gap, tracks, children }: { gap: number | null; tracks: number; children: ReactNode }) {
  return (
    <>
      {gap === null ? null : <div data-gap={gap} className="shrink-0 self-stretch" style={{ width: gapWidth(tracks) }} aria-hidden="true" />}
      {children}
    </>
  );
}

/** A short stroke in a relation's colour; the arrow points the way the relation reads. */
function LineSwatch({ colour, incoming = false }: { colour: string; incoming?: boolean }) {
  return (
    <svg width="18" height="8" viewBox="0 0 18 8" className="shrink-0" aria-hidden="true" style={incoming ? { transform: 'scaleX(-1)' } : undefined}>
      <line x1="1.5" y1="4" x2="12" y2="4" stroke={colour} strokeWidth="2" />
      <path d="M11 0.8 L17 4 L11 7.2 Z" fill={colour} />
    </svg>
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

/**
 * Eight line colours that stay apart side by side, colour-blind readers included (checked with the data-viz palette
 * validator against white). A relation keeps its colour as others are added: colours go to relations in the order
 * they were first recorded, and every relation past the eighth is drawn in slate.
 */
const LINE_COLOURS = ['#2563eb', '#ea580c', '#0d9488', '#7c3aed', '#a16207', '#db2777', '#15803d', '#0891b2'];
const OTHER_LINE = '#64748b';
const OTHER_GROUP = '__other';

function relationColours(edges: Relationship[]): Map<string, { group: string; colour: string }> {
  const order = edges
    .map((edge, index) => ({ edge, index }))
    .sort((a, b) => (a.edge.createdAt ?? '').localeCompare(b.edge.createdAt ?? '') || a.index - b.index);
  const colours = new Map<string, { group: string; colour: string }>();
  for (const { edge } of order) {
    if (colours.has(edge.relationTypeCode)) continue;
    const slot = colours.size;
    colours.set(
      edge.relationTypeCode,
      slot < LINE_COLOURS.length ? { group: edge.relationTypeCode, colour: LINE_COLOURS[slot] } : { group: OTHER_GROUP, colour: OTHER_LINE },
    );
  }
  return colours;
}

function sameLines(current: RoutedLine[], next: RoutedLine[]): boolean {
  return current.length === next.length && current.every((line, index) => line.id === next[index].id && line.d === next[index].d);
}

/** Scroll sideways only as far as it takes to show both cards. */
function reveal(scroller: HTMLElement, minX: number, maxX: number) {
  const view = scroller.clientWidth;
  if (view <= 0) return;
  const pad = 28;
  const from = scroller.scrollLeft;
  if (minX - pad >= from && maxX + pad <= from + view) return;
  const span = maxX - minX;
  const left = span + pad * 2 <= view ? Math.max(0, minX - pad) : Math.max(0, minX + span / 2 - view / 2);
  if (Math.abs(scroller.scrollLeft - left) > 2) scroller.scrollLeft = left;
}

/** Fullscreen zoom: Fit never scales up past MAX_FIT; the buttons step by ZOOM_STEP between MIN_ZOOM and MAX_ZOOM. */
const FRAME_PAD = 16;
/** A column's narrowest width: Tailwind min-w-60. */
const COLUMN_MIN_WIDTH = 240;
const MIN_ZOOM = 0.3;
const MAX_FIT = 1.25;
const MAX_ZOOM = 2;
const ZOOM_STEP = 1.2;

function clampZoom(value: number, max: number) {
  return Math.round(Math.min(max, Math.max(MIN_ZOOM, value)) * 100) / 100;
}

const LANE_TOP = 14;
const LANE_PITCH = 12;

/** Lane 0 runs nearest the cards; later lanes stack above it. */
function laneY(lane: number, lanes: number) {
  return LANE_TOP + (lanes - 1 - lane) * LANE_PITCH;
}

function laneBandHeight(lanes: number) {
  return LANE_TOP + (lanes - 1) * LANE_PITCH + 22;
}

function arrowHead(end: RoutedLine['end']) {
  const back = end.x - end.direction * 8;
  return `M ${end.x} ${end.y} L ${back} ${end.y - 4.5} L ${back} ${end.y + 4.5} Z`;
}

const CHIP_HEIGHT = 18;

/** Label chips for the lines in focus, moved down where two would overlap. */
function placeLabels(items: { id: string; x: number; y: number; text: string; colour: string }[]) {
  const placed: { id: string; x: number; y: number; text: string; colour: string; width: number }[] = [];
  for (const item of [...items].sort((a, b) => a.y - b.y || a.x - b.x)) {
    const width = Math.max(40, item.text.length * 6.1 + 16);
    let y = item.y;
    for (let tries = 0; tries <= placed.length; tries += 1) {
      const clash = placed.find(
        (other) => Math.abs(other.x - item.x) < (other.width + width) / 2 + 4 && Math.abs(other.y - y) < CHIP_HEIGHT + 3,
      );
      if (!clash) break;
      y = clash.y + CHIP_HEIGHT + 3;
    }
    placed.push({ ...item, y, width });
  }
  return placed;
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

/** A long generated key (spec.auth.protocol.project.7c48…) says less than the item's title. */
function shortName(item: KnowledgeItem | undefined, fallback: string): string {
  if (!item) return fallback;
  return item.key.length <= 16 ? item.key : item.title;
}

function connectionLine(
  edge: Relationship,
  item: KnowledgeItem,
  knowledge: KnowledgeItem[],
  phrases: Map<string, { phrase: string; inversePhrase: string | null }>,
): string {
  const otherId = edge.sourceItemId === item.id ? edge.targetItemId : edge.sourceItemId;
  const key = shortName(knowledge.find((entry) => entry.id === otherId), otherId.slice(0, 8));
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
