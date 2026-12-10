/**
 * Selection rules for approving only part of a plan proposal. They mirror the server (PlanImportSelection)
 * so the page can keep a consistent selection as boxes are ticked; the server still refuses anything
 * inconsistent. A child knowledge item needs its outline parent, a work item needs its dependencies, and
 * connections (relations, outline nodes, milestones, work links) follow the items they join. Repositories are
 * not chosen here: they all go to Source control, where people decide about them.
 */
export interface SelectablePayload {
  knowledge: Array<{ ref: string }>;
  outline: Array<{ itemRef: string; parentRef?: string | null }>;
  relations: Array<{ sourceRef: string; targetRef: string }>;
  milestones: Array<{ ref: string }>;
  workItems: Array<{ ref: string; milestoneRef?: string | null; dependsOnRefs?: string[] | null }>;
  codebaseTargets?: Array<{ ref: string }> | null;
}

export interface SelectionCounts {
  knowledge: number;
  outline: number;
  relations: number;
  milestones: number;
  workItems: number;
  codebaseTargets: number;
}

/** Ticking an item also ticks its outline ancestors; unticking removes everything below it. */
export function toggleKnowledge(
  payload: SelectablePayload,
  selected: ReadonlySet<string>,
  ref: string,
  on: boolean,
): Set<string> {
  const parentOf = new Map(payload.outline.map((n) => [n.itemRef, n.parentRef ?? null] as const));
  const next = new Set(selected);
  if (on) {
    for (let current: string | null = ref; current && !next.has(current); current = parentOf.get(current) ?? null) {
      next.add(current);
    }
    return next;
  }
  const childrenOf = new Map<string, string[]>();
  for (const [child, parent] of parentOf) {
    if (parent) childrenOf.set(parent, [...(childrenOf.get(parent) ?? []), child]);
  }
  const stack = [ref];
  while (stack.length > 0) {
    const current = stack.pop() as string;
    next.delete(current);
    stack.push(...(childrenOf.get(current) ?? []));
  }
  return next;
}

/** Ticking a work item also ticks what it depends on; unticking removes everything that depends on it. */
export function toggleWork(
  payload: SelectablePayload,
  selected: ReadonlySet<string>,
  ref: string,
  on: boolean,
): Set<string> {
  const dependsOn = new Map(payload.workItems.map((w) => [w.ref, w.dependsOnRefs ?? []] as const));
  const next = new Set(selected);
  if (on) {
    const stack = [ref];
    while (stack.length > 0) {
      const current = stack.pop() as string;
      if (next.has(current)) continue;
      next.add(current);
      stack.push(...(dependsOn.get(current) ?? []));
    }
    return next;
  }
  const stack = [ref];
  while (stack.length > 0) {
    const current = stack.pop() as string;
    next.delete(current);
    for (const [candidate, deps] of dependsOn) {
      if (deps.includes(current) && next.has(candidate)) stack.push(candidate);
    }
  }
  return next;
}

export function countSelection(
  payload: SelectablePayload,
  knowledge: ReadonlySet<string>,
  work: ReadonlySet<string>,
): SelectionCounts {
  const usedMilestones = new Set(
    payload.workItems.filter((w) => work.has(w.ref) && w.milestoneRef).map((w) => w.milestoneRef as string),
  );
  return {
    knowledge: payload.knowledge.filter((k) => knowledge.has(k.ref)).length,
    outline: payload.outline.filter((n) => knowledge.has(n.itemRef)).length,
    relations: payload.relations.filter((r) => knowledge.has(r.sourceRef) && knowledge.has(r.targetRef)).length,
    milestones: payload.milestones.filter((m) => usedMilestones.has(m.ref)).length,
    workItems: payload.workItems.filter((w) => work.has(w.ref)).length,
    codebaseTargets: (payload.codebaseTargets ?? []).length,
  };
}

/** What an approved proposal actually created, from its result mapping (ref to created id). */
export function countCreated(payload: SelectablePayload, mapping: Record<string, string> | null | undefined): SelectionCounts {
  const created = (prefix: string, refs: string[]) => refs.filter((r) => mapping?.[`${prefix}:${r}`]).length;
  const knowledgeRefs = new Set(payload.knowledge.map((k) => k.ref).filter((r) => mapping?.[`knowledge:${r}`]));
  return {
    knowledge: knowledgeRefs.size,
    outline: payload.outline.filter((n) => knowledgeRefs.has(n.itemRef)).length,
    relations: Object.keys(mapping ?? {}).filter((key) => key.startsWith('relation:')).length,
    milestones: created('milestone', payload.milestones.map((m) => m.ref)),
    workItems: created('work', payload.workItems.map((w) => w.ref)),
    codebaseTargets: created('codebase', (payload.codebaseTargets ?? []).map((t) => t.ref)),
  };
}

const plural = (n: number, one: string, many: string) => `${n} ${n === 1 ? one : many}`;

/** "5 knowledge items, 2 outline entries and 3 work items", leaving out kinds with a zero count. */
export function describeCounts(c: SelectionCounts): string {
  const parts = [
    c.knowledge > 0 ? plural(c.knowledge, 'knowledge item', 'knowledge items') : '',
    c.outline > 0 ? plural(c.outline, 'outline entry', 'outline entries') : '',
    c.relations > 0 ? plural(c.relations, 'relation', 'relations') : '',
    c.milestones > 0 ? plural(c.milestones, 'milestone', 'milestones') : '',
    c.workItems > 0 ? plural(c.workItems, 'work item', 'work items') : '',
    c.codebaseTargets > 0 ? plural(c.codebaseTargets, 'repository entry', 'repository entries') : '',
  ].filter(Boolean);
  if (parts.length === 0) return 'nothing';
  return parts.length > 1 ? `${parts.slice(0, -1).join(', ')} and ${parts[parts.length - 1]}` : parts[0];
}
