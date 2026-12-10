import type { ReactNode } from 'react';
import { relationWords, type RelationPhrase } from '../lib/catalogue';
import type { TemplateView } from '../lib/schemaForm';
import { ContentView } from './ContentView';

/** "This functional requirement is satisfied by component, interface" or "This goal is the source of requirements". */
export function typicalRelationText(
  relation: TemplateView['typicalRelations'][number],
  typeName: string,
  phrases: Map<string, RelationPhrase>,
): string {
  const known = phrases.get(relation.code);
  const phrase = known?.phrase ?? relationWords(relation.code);
  const subject = `This ${typeName.toLowerCase()}`;
  if (relation.direction === 'outgoing') return `${subject} ${phrase} ${relation.with}`;
  if (known?.inversePhrase) return `${subject} ${known.inversePhrase} ${relation.with}`;
  return `${relation.with.charAt(0).toUpperCase()}${relation.with.slice(1)} ${phrase} this ${typeName.toLowerCase()}`;
}

/**
 * The type's guidance beside its form: what it is for, how to tell a good one, when it is ready to decide on and to
 * build, what it is usually connected to, and a worked example. Advice only: the server still validates the content.
 */
export function TemplateGuide({
  template,
  phrases,
  itemVersion,
}: {
  template: TemplateView;
  phrases: Map<string, RelationPhrase>;
  /** The schema version the item is pinned to, when it differs from the template's. */
  itemVersion?: string;
}) {
  return (
    <aside className="space-y-4 rounded-xl border border-[var(--line)] bg-[var(--paper)] px-4 py-3 text-sm" aria-labelledby="guide-title">
      <div>
        <h4 id="guide-title" className="text-xs font-semibold uppercase tracking-wide text-[var(--muted)]">
          {template.category} · {template.name}
        </h4>
        <p className="mt-1.5 leading-relaxed">{template.useFor}</p>
        {template.notFor ? (
          <p className="mt-1.5 text-xs leading-relaxed text-[var(--muted)]">
            <span className="font-semibold text-[var(--ink)]">Not for:</span> {template.notFor}
          </p>
        ) : null}
        {itemVersion && itemVersion !== template.schemaVersion ? (
          <p className="mt-2 rounded-lg bg-white px-2.5 py-2 text-xs leading-relaxed text-[var(--muted)]" role="note">
            This item uses version {itemVersion}. A newer schema, {template.schemaVersion}, is available.
            Move the item onto it from Edit this item. Until then, fields added in {template.schemaVersion} are not on this item.
          </p>
        ) : null}
      </div>

      {template.checklist.length > 0 ? (
        <Section title="A good one">
          <ul className="space-y-1">
            {template.checklist.map((entry) => (
              <li key={entry} className="flex gap-2 text-xs leading-relaxed">
                <span aria-hidden="true" className="text-[var(--muted)]">☐</span>
                <span>{entry}</span>
              </li>
            ))}
          </ul>
        </Section>
      ) : null}

      <Section title="Ready to decide when">
        <Steps entries={template.readyToDecide} />
      </Section>
      <Section title="Ready to build when">
        <Steps entries={template.readyToBuild} />
      </Section>

      {template.typicalRelations.length > 0 ? (
        <Section title="Usually connected">
          <ul className="space-y-1.5">
            {template.typicalRelations.map((relation) => (
              <li key={`${relation.code}-${relation.direction}-${relation.with}`} className="text-xs leading-relaxed">
                <span className="font-semibold">{typicalRelationText(relation, template.name, phrases)}.</span>{' '}
                <span className="text-[var(--muted)]">{relation.why}</span>
              </li>
            ))}
          </ul>
        </Section>
      ) : null}

      <details>
        <summary className="cursor-pointer text-xs font-semibold text-[var(--signal)]">See a worked example</summary>
        <div className="mt-2">
          <ContentView raw={JSON.stringify(template.example, null, 2)} />
        </div>
      </details>
    </aside>
  );
}

function Section({ title, children }: { title: string; children: ReactNode }) {
  return (
    <section>
      <h5 className="text-[11px] font-semibold uppercase tracking-wide text-[var(--muted)]">{title}</h5>
      <div className="mt-1.5">{children}</div>
    </section>
  );
}

function Steps({ entries }: { entries: string[] }) {
  if (entries.length === 0) return <p className="text-xs italic text-[var(--muted)]">Not defined for this type.</p>;
  return (
    <ul className="list-disc space-y-1 pl-4 text-xs leading-relaxed">
      {entries.map((entry) => (
        <li key={entry}>{entry}</li>
      ))}
    </ul>
  );
}
