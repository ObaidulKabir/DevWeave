import type { KnowledgeKindSource } from '../lib/knowledgeKind';
import { knowledgeKind } from '../lib/knowledgeKind';

/** Category colour plus the template name, so two knowledge items of different kinds do not look the same. */
export function KnowledgeKindMark({
  typeId,
  templates,
}: {
  typeId: string;
  templates: readonly KnowledgeKindSource[];
}) {
  const kind = knowledgeKind(typeId, templates);
  return (
    <span
      className={`inline-flex max-w-full items-center gap-1.5 rounded-full border px-2 py-0.5 text-[11px] font-semibold leading-tight ${kind.chip}`}
      title={kind.useFor ?? kind.typeId}
    >
      <span className="h-2 w-2 shrink-0 rounded-full" style={{ backgroundColor: kind.accent }} aria-hidden="true" />
      <span>{kind.category}</span>
      <span className="font-medium">· {kind.name}</span>
    </span>
  );
}
