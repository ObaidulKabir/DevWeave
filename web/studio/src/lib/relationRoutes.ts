/**
 * Where the relation lines on the knowledge board run. The cards sit in category columns and a line never crosses a
 * card: it leaves its card from the side, runs down the gap beside the column, and reaches the other card from the
 * side. Two cards in the same column or in neighbouring columns meet in the gap between them. Cards further apart are
 * joined over the top of the board, each such line on a lane of its own.
 *
 * Planning needs only which column each card is in, so the board can size its gaps before it is drawn. Routing then
 * takes the measured cards and gaps and returns the paths.
 */

export interface RouteEdge {
  id: string;
  sourceId: string;
  targetId: string;
}

type Side = 'left' | 'right';

export interface PlannedEdge extends RouteEdge {
  sourceSide: Side;
  targetSide: Side;
  /** The gap beside the source card. Gap g is just left of column g, so gap 1 is between the first two columns. */
  sourceGap: number;
  /** The gap beside the target card; the same gap unless the line crosses the top of the board. */
  targetGap: number;
  /** The lane over the top of the board, or null when the line stays in one gap. Lane 0 is nearest the cards. */
  lane: number | null;
}

export interface RoutePlan {
  edges: PlannedEdge[];
  /** How many lines run down each gap, indexed by gap (0 to the number of columns). */
  gapTracks: number[];
  lanes: number;
}

export interface Box {
  left: number;
  right: number;
  top: number;
  bottom: number;
}

export interface RouteGeometry {
  cards: Map<string, Box>;
  /** The measured horizontal extent of each gap, indexed like gapTracks. */
  gaps: Map<number, { left: number; right: number }>;
  laneY: (lane: number) => number;
}

export interface RoutedLine {
  id: string;
  /** The path from the source card's edge to just short of the target card, where the arrowhead starts. */
  d: string;
  start: { x: number; y: number };
  /** The arrow's tip on the target card's edge, and which way it points (1 is right). */
  end: { x: number; y: number; direction: 1 | -1 };
  /** Where a label sits on the line: the middle of its lane, or of its run down the gap. */
  label: { x: number; y: number };
}

/** Width a gap needs for this many lines side by side. */
export function gapWidth(tracks: number): number {
  return tracks === 0 ? 16 : Math.min(140, Math.max(28, 14 + tracks * TRACK_SPACING));
}

export const TRACK_SPACING = 9;
const ARROW = 7;
const CORNER = 7;

export function planRoutes(edges: RouteEdge[], columnOf: (id: string) => number | undefined, columnCount: number): RoutePlan {
  const planned: PlannedEdge[] = [];
  for (const edge of edges) {
    const s = columnOf(edge.sourceId);
    const t = columnOf(edge.targetId);
    if (s === undefined || t === undefined) continue;
    if (s === t) {
      planned.push({ ...edge, sourceSide: 'right', targetSide: 'right', sourceGap: s + 1, targetGap: s + 1, lane: null });
    } else if (t === s + 1) {
      planned.push({ ...edge, sourceSide: 'right', targetSide: 'left', sourceGap: t, targetGap: t, lane: null });
    } else if (t === s - 1) {
      planned.push({ ...edge, sourceSide: 'left', targetSide: 'right', sourceGap: s, targetGap: s, lane: null });
    } else if (t > s) {
      planned.push({ ...edge, sourceSide: 'right', targetSide: 'left', sourceGap: s + 1, targetGap: t, lane: 0 });
    } else {
      planned.push({ ...edge, sourceSide: 'left', targetSide: 'right', sourceGap: s, targetGap: t + 1, lane: 0 });
    }
  }

  // Lanes: the shortest crossings nearest the cards; two crossings share a lane only when they do not overlap.
  const long = planned
    .filter((edge) => edge.lane !== null)
    .sort((a, b) => span(a) - span(b) || low(a) - low(b) || a.id.localeCompare(b.id));
  const laneEnds: number[] = [];
  for (const edge of long) {
    const lane = laneEnds.findIndex((end) => end < low(edge));
    const chosen = lane === -1 ? laneEnds.length : lane;
    laneEnds[chosen] = high(edge);
    edge.lane = chosen;
  }

  const gapTracks = Array.from({ length: columnCount + 1 }, () => 0);
  for (const edge of planned) {
    gapTracks[edge.sourceGap] += 1;
    if (edge.targetGap !== edge.sourceGap) gapTracks[edge.targetGap] += 1;
  }
  return { edges: planned, gapTracks, lanes: laneEnds.length };
}

const low = (edge: PlannedEdge) => Math.min(edge.sourceGap, edge.targetGap);
const high = (edge: PlannedEdge) => Math.max(edge.sourceGap, edge.targetGap);
const span = (edge: PlannedEdge) => high(edge) - low(edge);

export interface Usage {
  edgeId: string;
  /** Rows where a line joins this run from a card on the gap's left, and from a card on its right. */
  fromLeft: number[];
  fromRight: number[];
  top: number;
  bottom: number;
}

export function routeLines(plan: RoutePlan, geometry: RouteGeometry): RoutedLine[] {
  const { cards, gaps, laneY } = geometry;
  const edges = plan.edges.filter((edge) => cards.has(edge.sourceId) && cards.has(edge.targetId));
  const centre = (id: string) => {
    const box = cards.get(id)!;
    return (box.top + box.bottom) / 2;
  };

  // Ports: several lines on one side of a card are spread down it, ordered by where each is heading.
  const ends = new Map<string, { key: string; heading: number }[]>();
  const port = new Map<string, number>();
  const addEnd = (edge: PlannedEdge, which: 'source' | 'target') => {
    const id = which === 'source' ? edge.sourceId : edge.targetId;
    const side = which === 'source' ? edge.sourceSide : edge.targetSide;
    const other = which === 'source' ? edge.targetId : edge.sourceId;
    const heading = edge.lane !== null ? -Infinity : centre(other);
    const list = ends.get(`${id}:${side}`) ?? [];
    list.push({ key: `${edge.id}:${which}`, heading });
    ends.set(`${id}:${side}`, list);
  };
  for (const edge of edges) {
    addEnd(edge, 'source');
    addEnd(edge, 'target');
  }
  for (const [cardSide, list] of ends) {
    const box = cards.get(cardSide.slice(0, cardSide.lastIndexOf(':')))!;
    list.sort((a, b) => a.heading - b.heading || a.key.localeCompare(b.key));
    const inset = Math.min(18, (box.bottom - box.top) / 4);
    const room = box.bottom - box.top - inset * 2;
    list.forEach((end, index) => {
      port.set(end.key, list.length === 1 ? (box.top + box.bottom) / 2 : box.top + inset + (room * index) / (list.length - 1));
    });
  }

  const sideX = (id: string, side: Side) => (side === 'right' ? cards.get(id)!.right : cards.get(id)!.left);
  const sy = (edge: PlannedEdge) => port.get(`${edge.id}:source`)!;
  const ty = (edge: PlannedEdge) => port.get(`${edge.id}:target`)!;

  // Runs down each gap, ordered so the fewest lines cross.
  const usages = new Map<number, Usage[]>();
  const use = (gap: number, usage: Usage) => usages.set(gap, [...(usages.get(gap) ?? []), usage]);
  const stub = (side: Side, y: number) => (side === 'right' ? { fromLeft: [y], fromRight: [] } : { fromLeft: [], fromRight: [y] });
  for (const edge of edges) {
    const y1 = sy(edge);
    const y2 = ty(edge);
    if (edge.lane === null) {
      const a = stub(edge.sourceSide, y1);
      const b = stub(edge.targetSide, y2);
      use(edge.sourceGap, {
        edgeId: edge.id,
        fromLeft: [...a.fromLeft, ...b.fromLeft],
        fromRight: [...a.fromRight, ...b.fromRight],
        top: Math.min(y1, y2),
        bottom: Math.max(y1, y2),
      });
    } else {
      const lane = laneY(edge.lane);
      use(edge.sourceGap, { edgeId: `${edge.id}`, ...stub(edge.sourceSide, y1), top: Math.min(lane, y1), bottom: Math.max(lane, y1) });
      use(edge.targetGap, { edgeId: `${edge.id}>`, ...stub(edge.targetSide, y2), top: Math.min(lane, y2), bottom: Math.max(lane, y2) });
    }
  }
  const trackX = new Map<string, number>();
  for (const [gap, list] of usages) {
    const bounds = gaps.get(gap);
    if (!bounds) continue;
    const order = untangle(list);
    const width = Math.max(0, bounds.right - bounds.left - 12);
    const spacing = order.length > 1 ? Math.min(TRACK_SPACING, width / (order.length - 1)) : 0;
    const first = (bounds.left + bounds.right) / 2 - (spacing * (order.length - 1)) / 2;
    order.forEach((usage, index) => trackX.set(usage.edgeId, first + spacing * index));
  }

  return edges.flatMap((edge) => {
    const x1 = sideX(edge.sourceId, edge.sourceSide);
    const x2 = sideX(edge.targetId, edge.targetSide);
    const y1 = sy(edge);
    const y2 = ty(edge);
    const a = trackX.get(edge.id);
    if (a === undefined) return [];
    let points: [number, number][];
    let label: { x: number; y: number };
    if (edge.lane === null) {
      points = [[x1, y1], [a, y1], [a, y2], [x2, y2]];
      label = { x: a, y: (y1 + y2) / 2 };
    } else {
      const b = trackX.get(`${edge.id}>`);
      if (b === undefined) return [];
      const lane = laneY(edge.lane);
      points = [[x1, y1], [a, y1], [a, lane], [b, lane], [b, y2], [x2, y2]];
      label = { x: (a + b) / 2, y: lane };
    }
    const before = points[points.length - 2][0];
    const direction: 1 | -1 = x2 >= before ? 1 : -1;
    points[points.length - 1] = [x2 - direction * ARROW, y2];
    return [{ id: edge.id, d: roundedPath(points), start: { x: x1, y: y1 }, end: { x: x2, y: y2, direction }, label }];
  });
}

/** How many times the lines in one gap cross, for runs placed left to right in this order. */
export function crossings(order: Usage[]): number {
  let count = 0;
  for (let i = 0; i < order.length; i += 1) {
    for (let j = i + 1; j < order.length; j += 1) {
      const left = order[i];
      const right = order[j];
      for (const y of right.fromLeft) if (left.top < y && y < left.bottom) count += 1;
      for (const y of left.fromRight) if (right.top < y && y < right.bottom) count += 1;
    }
  }
  return count;
}

/** Order the runs in a gap so few lines cross: lines from the left nearest the left, then move one run at a time while it helps. */
function untangle(list: Usage[]): Usage[] {
  let order = [...list].sort(
    (a, b) =>
      a.fromRight.length - a.fromLeft.length - (b.fromRight.length - b.fromLeft.length) ||
      a.bottom - a.top - (b.bottom - b.top) ||
      a.edgeId.localeCompare(b.edgeId),
  );
  let best = crossings(order);
  for (let pass = 0; pass < 12 && best > 0; pass += 1) {
    let improved = false;
    for (let from = 0; from < order.length; from += 1) {
      for (let to = 0; to < order.length; to += 1) {
        if (to === from) continue;
        const next = [...order];
        const [moved] = next.splice(from, 1);
        next.splice(to, 0, moved);
        const cost = crossings(next);
        if (cost < best) {
          order = next;
          best = cost;
          improved = true;
        }
      }
    }
    if (!improved) break;
  }
  return order;
}

/** A path through right-angled points with softened corners. */
export function roundedPath(input: [number, number][]): string {
  const points = input.filter(
    (point, index) => index === 0 || point[0] !== input[index - 1][0] || point[1] !== input[index - 1][1],
  );
  const kept = points.filter((point, index) => {
    if (index === 0 || index === points.length - 1) return true;
    const [px, py] = points[index - 1];
    const [nx, ny] = points[index + 1];
    return !((px === point[0] && point[0] === nx) || (py === point[1] && point[1] === ny));
  });
  if (kept.length === 0) return '';
  const parts = [`M ${fmt(kept[0][0])} ${fmt(kept[0][1])}`];
  for (let index = 1; index < kept.length - 1; index += 1) {
    const [x, y] = kept[index];
    const [px, py] = kept[index - 1];
    const [nx, ny] = kept[index + 1];
    const inLength = Math.hypot(x - px, y - py);
    const outLength = Math.hypot(nx - x, ny - y);
    const radius = Math.min(CORNER, inLength / 2, outLength / 2);
    const ax = x - ((x - px) / (inLength || 1)) * radius;
    const ay = y - ((y - py) / (inLength || 1)) * radius;
    const bx = x + ((nx - x) / (outLength || 1)) * radius;
    const by = y + ((ny - y) / (outLength || 1)) * radius;
    parts.push(`L ${fmt(ax)} ${fmt(ay)}`, `Q ${fmt(x)} ${fmt(y)} ${fmt(bx)} ${fmt(by)}`);
  }
  const last = kept[kept.length - 1];
  if (kept.length > 1) parts.push(`L ${fmt(last[0])} ${fmt(last[1])}`);
  return parts.join(' ');
}

const fmt = (value: number) => (Number.isFinite(value) ? Math.round(value * 10) / 10 : 0);
