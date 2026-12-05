import { useState } from 'react';
import { humanizeKey, parseContent } from '../lib/content';
import type { FieldChange } from '../lib/content';
import type { FormField } from '../lib/schemaForm';

/** The label a field's schema or template gives it, falling back to its name in words. */
function labelOf(key: string, fields: FormField[] | undefined): string {
  return fields?.find((field) => field.name === key)?.label ?? humanizeKey(key);
}

function membersOf(key: string, fields: FormField[] | undefined): FormField[] | undefined {
  return fields?.find((field) => field.name === key)?.fields;
}

/** Entries in the order the form shows them (stored content may be reordered by the database), unknown ones last. */
function ordered(value: Record<string, unknown>, fields: FormField[] | undefined): [string, unknown][] {
  const entries = Object.entries(value);
  if (!fields) return entries;
  const rank = (key: string) => {
    const index = fields.findIndex((field) => field.name === key);
    return index === -1 ? fields.length : index;
  };
  return entries.sort(([a], [b]) => rank(a) - rank(b));
}

/** An acceptance criterion or similar `{ id, statement }` row reads better as one line than as a labelled block. */
function isCriterion(entry: unknown): entry is { id: string; statement: string } {
  if (typeof entry !== 'object' || entry === null || Array.isArray(entry)) return false;
  const keys = Object.keys(entry);
  const record = entry as Record<string, unknown>;
  return keys.length === 2 && typeof record.id === 'string' && typeof record.statement === 'string';
}

function Value({ value, depth = 0, fields }: { value: unknown; depth?: number; fields?: FormField[] }) {
  if (value === null || value === undefined || value === '') {
    return <span className="text-sm italic text-[var(--muted)]">Not provided</span>;
  }
  if (Array.isArray(value)) {
    if (value.length === 0) return <span className="text-sm italic text-[var(--muted)]">None</span>;
    if (value.every(isCriterion)) {
      return (
        <ol className="space-y-1.5 text-sm leading-relaxed">
          {value.map((entry, index) => (
            <li key={index} className="flex gap-3">
              <span className="mt-0.5 shrink-0 rounded bg-slate-100 px-1.5 font-mono text-xs font-semibold text-slate-700">{entry.id}</span>
              <span>{entry.statement}</span>
            </li>
          ))}
        </ol>
      );
    }
    return (
      <ul className="list-disc space-y-1 pl-5 text-sm leading-relaxed">
        {value.map((entry, index) => (
          <li key={index}>
            <Value value={entry} depth={depth + 1} fields={fields} />
          </li>
        ))}
      </ul>
    );
  }
  if (typeof value === 'object') {
    return (
      <dl className={`space-y-3 ${depth > 0 ? 'border-l-2 border-[var(--line)] pl-4' : ''}`}>
        {ordered(value as Record<string, unknown>, fields).map(([key, entry]) => (
          <div key={key}>
            <dt className="text-[11px] font-semibold uppercase tracking-wide text-[var(--muted)]">{labelOf(key, fields)}</dt>
            <dd className="mt-1">
              <Value value={entry} depth={depth + 1} fields={membersOf(key, fields)} />
            </dd>
          </div>
        ))}
      </dl>
    );
  }
  if (typeof value === 'boolean') return <span className="text-sm">{value ? 'Yes' : 'No'}</span>;
  return <p className="whitespace-pre-wrap text-sm leading-relaxed">{String(value)}</p>;
}

/**
 * Reads revision content as a labelled document; the raw JSON stays one click away. `changed` highlights fields that
 * differ from the previous revision. `form`, when known, supplies the labels the type's schema and template use.
 */
export function ContentView({
  raw,
  changed,
  onAsk,
  form,
}: {
  raw: string;
  changed?: FieldChange[] | null;
  onAsk?: (field: string) => void;
  form?: FormField | null;
}) {
  const fields = form?.fields;
  const [showRaw, setShowRaw] = useState(false);
  const parsed = parseContent(raw);
  const changedTop = new Set((changed ?? []).map((change) => change.path.split('.')[0]));

  return (
    <div className="space-y-3">
      {parsed.ok && !showRaw ? (
        typeof parsed.value === 'object' && parsed.value !== null && !Array.isArray(parsed.value) ? (
          <dl className="space-y-4">
            {ordered(parsed.value as Record<string, unknown>, fields).map(([key, entry]) => (
              <div
                key={key}
                className={`rounded-xl border px-4 py-3 ${
                  changedTop.has(key) ? 'border-amber-300 bg-amber-50/60' : 'border-[var(--line)] bg-white'
                }`}
              >
                <dt className="flex items-center gap-2 text-[11px] font-semibold uppercase tracking-wide text-[var(--muted)]">
                  {labelOf(key, fields)}
                  {changedTop.has(key) ? <span className="rounded bg-amber-200 px-1.5 py-0.5 text-amber-900">changed</span> : null}
                  {onAsk ? (
                    <button
                      type="button"
                      className="ml-auto text-[11px] font-semibold normal-case tracking-normal text-[var(--signal)] hover:underline"
                      onClick={() => onAsk(key)}
                      aria-label={`Ask the agent about ${labelOf(key, fields)}`}
                    >
                      Ask about this
                    </button>
                  ) : null}
                </dt>
                <dd className="mt-1.5">
                  <Value value={entry} fields={membersOf(key, fields)} />
                </dd>
              </div>
            ))}
          </dl>
        ) : (
          <div className="rounded-xl border border-[var(--line)] bg-white px-4 py-3">
            <Value value={parsed.value} />
          </div>
        )
      ) : (
        <>
          {!parsed.ok ? (
            <p className="text-xs text-amber-800" role="status">
              This content is not valid JSON ({parsed.error}), so it is shown as stored.
            </p>
          ) : null}
          <pre className="max-h-96 overflow-auto rounded-xl bg-[var(--ink)] p-4 text-xs text-teal-50">{raw}</pre>
        </>
      )}
      {parsed.ok ? (
        <button type="button" className="text-xs font-semibold text-[var(--signal)] hover:underline" onClick={() => setShowRaw((v) => !v)}>
          {showRaw ? 'Show as document' : 'Show raw JSON'}
        </button>
      ) : null}
    </div>
  );
}
