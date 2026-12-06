import { useMemo } from 'react';
import { useRelationTypes, useTemplates, type RelationTypeView } from '../lib/catalogue';

/** "requirements.functional, plan.requirement" as "Functional requirement"; earlier plan.* and design.* names are left out. */
function typeNames(typeIds: string[], names: Map<string, string>): string {
  if (typeIds.length === 0) return 'any item';
  const known = typeIds.map((id) => names.get(id)).filter((name): name is string => Boolean(name));
  const shown = known.length > 0 ? known : typeIds;
  return shown.map((name) => name.toLowerCase()).join(', ');
}

/** What a relation may connect, in one sentence. */
export function endpointRule(type: RelationTypeView, names: Map<string, string>): string {
  if (type.withinFamily) return 'Between two items of the same family, such as two requirements.';
  const from = typeNames(type.allowedSourceTypeIds ?? [], names);
  const to = typeNames(type.allowedTargetTypeIds ?? [], names);
  return from === 'any item' && to === 'any item' ? 'Between any two items.' : `From ${from} to ${to}.`;
}

/**
 * Every relation a design can use, by what it is for: how it reads, what it means and what it may connect. Relations
 * kept only for existing designs are left out.
 */
export function RelationGuide() {
  const types = useRelationTypes();
  const templates = useTemplates();
  const names = useMemo(() => new Map(templates.map((template) => [template.typeId, template.name])), [templates]);
  const groups = useMemo(() => {
    const byGroup = new Map<string, RelationTypeView[]>();
    for (const type of types) {
      if (type.offered === false) continue;
      const group = type.group ?? 'Added by this installation';
      byGroup.set(group, [...(byGroup.get(group) ?? []), type]);
    }
    return [...byGroup.entries()];
  }, [types]);

  if (groups.length === 0) return <p className="px-5 py-4 text-sm text-[var(--muted)]">The list of relations could not be loaded.</p>;
  return (
    <div className="divide-y divide-[var(--line)]">
      {groups.map(([group, members]) => (
        <details key={group} className="px-5 py-3">
          <summary className="cursor-pointer text-sm font-semibold">
            {group} <span className="font-normal text-[var(--muted)]">({members.map((type) => type.phrase ?? type.code).join(', ')})</span>
          </summary>
          <dl className="mt-3 space-y-3">
            {members.map((type) => (
              <div key={type.code}>
                <dt className="text-sm">
                  <span className="font-semibold">{type.phrase ?? type.code}</span>
                  {type.inversePhrase && type.inversePhrase !== type.phrase ? (
                    <span className="text-[var(--muted)]"> / {type.inversePhrase}</span>
                  ) : null}{' '}
                  <span className="font-mono text-[11px] text-[var(--muted)]">{type.code}</span>
                </dt>
                <dd className="mt-0.5 text-xs leading-relaxed text-[var(--muted)]">
                  {type.meaning ? `${type.meaning} ` : ''}
                  {endpointRule(type, names)}
                  {type.details?.length ? ` It can also say: ${type.details.map((field) => field.label.toLowerCase()).join(', ')}.` : ''}
                </dd>
              </div>
            ))}
          </dl>
        </details>
      ))}
    </div>
  );
}
