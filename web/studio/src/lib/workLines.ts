import type { Box } from './relationRoutes';

/** A line on the work board, from the card it starts at to the card its arrow points at. */
export interface WorkLine {
  id: string;
  from: string;
  to: string;
  kind: 'wait' | 'pin';
  d: string;
}

/** How far a line swings out beside a column, and how much further each next one does. */
const SWING = 24;
const STEP = 6;

const middle = (box: Box) => (box.left + box.right) / 2;
/** Lines leave a card below its middle and arrive above it, so that a chain of waits does not run over itself. */
const leaves = (box: Box) => box.top + (box.bottom - box.top) * 0.62;
const arrives = (box: Box) => box.top + (box.bottom - box.top) * 0.36;
const round = (value: number) => Math.round(value * 10) / 10;
const curve = (points: number[]) => {
  const [ax, ay, bx, by, cx, cy, dx, dy] = points.map(round);
  return `M ${ax} ${ay} C ${bx} ${by}, ${cx} ${cy}, ${dx} ${dy}`;
};

/**
 * The way from the work that must finish first to the work that waits for it. In one column it swings out to the right of it; to
 * another column it goes from the side of one card to the near side of the other.
 */
export function waitPath(from: Box, to: Box, nth = 0): string {
  const [startY, endY] = [leaves(from), arrives(to)];
  if (to.left >= from.right || to.right <= from.left) {
    const ahead = to.left >= from.right;
    const [startX, endX] = ahead ? [from.right, to.left] : [from.left, to.right];
    const pull = Math.max(SWING, Math.abs(endX - startX) / 2) * (ahead ? 1 : -1);
    return curve([startX, startY, startX + pull, startY, endX - pull, endY, endX, endY]);
  }
  const out = SWING + (nth % 3) * STEP;
  return curve([from.right, startY, from.right + out, startY, to.right + out, endY, to.right, endY]);
}

/** The way from a piece of work up to the knowledge it builds, which stands above the columns. */
export function pinPath(work: Box, knowledge: Box): string {
  const [startX, endX] = [middle(work), middle(knowledge)];
  const pull = Math.max(SWING, (work.top - knowledge.bottom) / 2);
  return curve([startX, work.top, startX, work.top - pull, endX, knowledge.bottom + pull, endX, knowledge.bottom]);
}
