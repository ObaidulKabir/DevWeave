import type { Milestone, WorkItem } from './types';

export const WORK_GUTTER = 40;

export interface WorkLaneNode {
  id: string;
  y: number;
  subtitle: string;
  detail?: string;
}

export interface WorkMilestoneBand {
  id: string;
  label: string;
  y: number;
  height: number;
  count: number;
}

/**
 * Stacks work inside milestone bands, prerequisites above the work that waits for them.
 * The lane is wider than a card so a dependency line can run in the gutter beside the band.
 */
export function layoutWorkLane(
  workItems: WorkItem[],
  milestones: Milestone[],
  x: number,
  startY: number,
  nodeW: number,
  row: number,
): { nodes: WorkLaneNode[]; bands: WorkMilestoneBand[]; laneWidth: number; width: number } {
  const laneWidth = nodeW + WORK_GUTTER + 28;
  const groups = [
    ...milestones.map((milestone) => ({
      id: milestone.id,
      label: `${milestone.key} · ${milestone.title}`,
      items: workItems.filter((item) => item.milestoneId === milestone.id),
    })),
    {
      id: '',
      label: 'No milestone',
      items: workItems.filter((item) => !milestones.some((milestone) => milestone.id === item.milestoneId)),
    },
  ].filter((group) => group.id || group.items.length > 0);

  const nodes: WorkLaneNode[] = [];
  const bands: WorkMilestoneBand[] = [];
  let cursor = startY;
  for (const group of groups) {
    const bandY = cursor;
    cursor += 28;
    for (const item of dependencyOrder(group.items)) {
      const description = item.description?.trim().replace(/\s+/g, ' ') ?? '';
      nodes.push({
        id: item.id,
        y: cursor,
        subtitle: workPlace(item, workItems, milestones),
        detail: description || undefined,
      });
      cursor += row;
    }
    if (group.items.length === 0) cursor += 22;
    bands.push({
      id: group.id,
      label: group.label,
      y: bandY,
      height: Math.max(row, cursor - bandY + 8),
      count: group.items.length,
    });
    cursor += 18;
  }

  return { nodes, bands, laneWidth, width: x + laneWidth + 24 };
}

export function workDependencyPath(
  from: { x: number; y: number },
  to: { x: number; y: number },
  nodeW: number,
  nodeH: number,
) {
  const gutter = Math.max(from.x, to.x) + nodeW + WORK_GUTTER;
  const y1 = from.y + nodeH / 2;
  const y2 = to.y + nodeH / 2;
  return `M ${from.x + nodeW} ${y1} H ${gutter} V ${y2} H ${to.x + nodeW + 6}`;
}

/** Prerequisites in this set come first. A cycle falls back to key order so every item is still placed. */
export function dependencyOrder(items: WorkItem[]): WorkItem[] {
  const ids = new Set(items.map((item) => item.id));
  const remaining = new Map(items.map((item) => [item.id, item]));
  const placed: WorkItem[] = [];
  const byKey = (a: WorkItem, b: WorkItem) => a.key.localeCompare(b.key, undefined, { numeric: true });
  while (remaining.size > 0) {
    const ready = [...remaining.values()]
      .filter((item) => (item.dependsOn ?? []).every((id) => !ids.has(id) || !remaining.has(id)))
      .sort(byKey);
    const next = ready[0] ?? [...remaining.values()].sort(byKey)[0];
    remaining.delete(next.id);
    placed.push(next);
  }
  return placed;
}

export function workPlace(item: WorkItem, workItems: WorkItem[], milestones: Milestone[]) {
  const milestone = milestones.find((candidate) => candidate.id === item.milestoneId);
  const waits = (item.dependsOn ?? []).map(
    (id) => workItems.find((work) => work.id === id)?.key ?? id.slice(0, 8),
  );
  const place = milestone ? milestone.key : 'No milestone';
  return waits.length > 0 ? `${place} · waits for ${waits.join(', ')}` : `${place} · nothing blocks it`;
}
