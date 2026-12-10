import { describe, expect, it } from 'vitest';
import { crossings, planRoutes, roundedPath, routeLines, type Box } from '../src/lib/relationRoutes';

const columnOf = (columns: Record<string, number>) => (id: string) => columns[id];

describe('relation routes', () => {
  it('keeps neighbouring and same-column lines in one gap, and sends longer ones over the top', () => {
    const plan = planRoutes(
      [
        { id: 'next', sourceId: 'a', targetId: 'b' },
        { id: 'back', sourceId: 'b', targetId: 'a' },
        { id: 'same', sourceId: 'a', targetId: 'a2' },
        { id: 'far', sourceId: 'a', targetId: 'c' },
      ],
      columnOf({ a: 0, a2: 0, b: 1, c: 2 }),
      3,
    );
    const byId = new Map(plan.edges.map((edge) => [edge.id, edge]));
    expect(byId.get('next')).toMatchObject({ sourceSide: 'right', targetSide: 'left', sourceGap: 1, targetGap: 1, lane: null });
    expect(byId.get('back')).toMatchObject({ sourceSide: 'left', targetSide: 'right', sourceGap: 1, targetGap: 1, lane: null });
    expect(byId.get('same')).toMatchObject({ sourceSide: 'right', targetSide: 'right', sourceGap: 1, lane: null });
    expect(byId.get('far')).toMatchObject({ sourceSide: 'right', targetSide: 'left', sourceGap: 1, targetGap: 2, lane: 0 });
    expect(plan.gapTracks).toEqual([0, 4, 1, 0]);
    expect(plan.lanes).toBe(1);
  });

  it('shares a lane only between crossings that do not overlap', () => {
    const plan = planRoutes(
      [
        { id: 'left', sourceId: 'c0', targetId: 'c2' },
        { id: 'right', sourceId: 'c3', targetId: 'c5' },
        { id: 'wide', sourceId: 'c0', targetId: 'c5' },
      ],
      columnOf({ c0: 0, c2: 2, c3: 3, c5: 5 }),
      6,
    );
    const lane = (id: string) => plan.edges.find((edge) => edge.id === id)!.lane;
    expect(lane('left')).toBe(lane('right'));
    expect(lane('wide')).not.toBe(lane('left'));
    expect(plan.lanes).toBe(2);
  });

  it('orders the runs in a gap so the lines do not cross', () => {
    const cards = new Map<string, Box>([
      ['a1', { left: 0, right: 100, top: 80, bottom: 120 }],
      ['b1', { left: 0, right: 100, top: 130, bottom: 170 }],
      ['a2', { left: 140, right: 240, top: 180, bottom: 220 }],
      ['b2', { left: 140, right: 240, top: 280, bottom: 320 }],
    ]);
    const plan = planRoutes(
      [
        { id: 'A', sourceId: 'a1', targetId: 'a2' },
        { id: 'B', sourceId: 'b1', targetId: 'b2' },
      ],
      columnOf({ a1: 0, b1: 0, a2: 1, b2: 1 }),
      2,
    );
    const lines = routeLines(plan, { cards, gaps: new Map([[1, { left: 100, right: 140 }]]), laneY: () => 0 });
    const track = (id: string) => lines.find((line) => line.id === id)!.label.x;
    // A runs 100 → 200 and B 150 → 300: with B nearer the left neither crosses the other.
    expect(track('B')).toBeLessThan(track('A'));
    expect(lines.find((line) => line.id === 'A')).toMatchObject({ start: { x: 100, y: 100 }, end: { x: 140, y: 200, direction: 1 } });
  });

  it('counts where a line from a card crosses another run in the gap', () => {
    const a = { edgeId: 'A', fromLeft: [100], fromRight: [200], top: 100, bottom: 200 };
    const b = { edgeId: 'B', fromLeft: [150], fromRight: [300], top: 150, bottom: 300 };
    expect(crossings([a, b])).toBe(2);
    expect(crossings([b, a])).toBe(0);
  });

  it('softens the corners and drops points on a straight run', () => {
    expect(roundedPath([[0, 0], [10, 0], [20, 0], [20, 30]])).toBe('M 0 0 L 13 0 Q 20 0 20 7 L 20 30');
    expect(roundedPath([[0, 5], [0, 5], [8, 5]])).toBe('M 0 5 L 8 5');
  });
});
