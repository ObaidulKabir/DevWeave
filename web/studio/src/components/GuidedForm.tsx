import { useEffect, useLayoutEffect, useRef, useState, type TextareaHTMLAttributes } from 'react';
import {
  asText,
  blankRow,
  exampleText,
  fromText,
  isObject,
  prune,
  singularLabel,
  type FormField,
} from '../lib/schemaForm';

type Obj = Record<string, unknown>;

/**
 * A field's new value, or a function from the latest value to the new one. Containers pass functions upward, so a
 * change always lands on the latest content and two changes in quick succession never overwrite each other.
 */
type OnValue = (change: unknown) => void;

function resolve(change: unknown, previous: unknown): unknown {
  return typeof change === 'function' ? (change as (previous: unknown) => unknown)(previous) : change;
}

const asObj = (value: unknown): Obj => (isObject(value) ? value : {});
const asRows = (value: unknown): unknown[] => (Array.isArray(value) ? value : []);

/** Changes one member of an object. */
function atKey(onValue: OnValue, name: string): OnValue {
  return (change) =>
    onValue((previous: unknown) => {
      const current = asObj(previous);
      return { ...current, [name]: resolve(change, current[name]) };
    });
}

/** Changes one cell of one table row. */
function atCell(onValue: OnValue, index: number, name: string): OnValue {
  return (change) =>
    onValue((previous: unknown) =>
      asRows(previous).map((row, rowIndex) => {
        if (rowIndex !== index) return row;
        const current = asObj(row);
        return { ...current, [name]: resolve(change, current[name]) };
      }),
    );
}

// Fields that take a whole row; short text, numbers and dates sit two to a row. Choices take a row so their buttons do not wrap.
const WIDE: FormField['kind'][] = ['longText', 'list', 'table', 'group', 'map', 'json', 'choice'];
const SEGMENTED_LIMIT = 6;

/** A text box that grows with its text, so a long criterion is read in full without scrolling inside it. */
function GrowingTextarea(props: TextareaHTMLAttributes<HTMLTextAreaElement>) {
  const ref = useRef<HTMLTextAreaElement>(null);
  useLayoutEffect(() => {
    const box = ref.current;
    if (!box) return;
    box.style.height = 'auto';
    if (box.scrollHeight > 0) box.style.height = `${box.scrollHeight + 2}px`;
  }, [props.value]);
  return <textarea ref={ref} rows={2} {...props} />;
}

function serialize(working: unknown, form: FormField): string {
  return JSON.stringify(prune(working, form), null, 2);
}

/**
 * Edits revision content through labelled fields built from the item's schema. It keeps its own working copy, so a
 * row someone just added stays on screen while still empty, and reports the document to save (empty optional
 * fields dropped) on every change. When the content changes from outside, for example after editing the JSON, the
 * working copy is read again.
 */
export function GuidedForm({
  form,
  value,
  onChange,
  idPrefix = 'field',
}: {
  form: FormField;
  value: string;
  onChange: (next: string) => void;
  /** Keeps the inputs' ids apart when a page shows two forms. */
  idPrefix?: string;
}) {
  const [working, setWorking] = useState<unknown>(() => parse(value));
  const latest = useRef<unknown>(working);
  const lastEmitted = useRef<string>(value);

  useEffect(() => {
    if (value === lastEmitted.current) return;
    lastEmitted.current = value;
    latest.current = parse(value);
    setWorking(latest.current);
  }, [value]);

  const update: OnValue = (change) => {
    const next = resolve(change, latest.current);
    latest.current = next;
    setWorking(next);
    const document = serialize(next, form);
    lastEmitted.current = document;
    onChange(document);
  };

  const fields = form.fields ?? [];
  const root = isObject(working) ? working : {};

  if (form.kind === 'map') {
    return <MapInput id={`${idPrefix}-root`} value={working} onValue={update} />;
  }

  return (
    <div className="space-y-4">
      {fields.map((field) =>
        field.name === 'facets' && field.kind === 'group' ? (
          <section key={field.name} className="rounded-xl border border-[var(--line)] bg-[var(--paper)] px-4 py-3" aria-labelledby="facets-title">
            <h4 id="facets-title" className="text-xs font-semibold">
              {field.label}{' '}
              <span className="font-normal text-[var(--muted)]">(optional: for weighing this item against others)</span>
            </h4>
            <div className="mt-3 grid gap-3 sm:grid-cols-2">
              {(field.fields ?? []).map((facet) => (
                <div key={facet.name} className={WIDE.includes(facet.kind) ? 'sm:col-span-2' : undefined}>
                  <FieldBlock
                    field={facet}
                    id={`${idPrefix}-facets-${facet.name}`}
                    value={asObj(root.facets)[facet.name]}
                    onValue={atKey(atKey(update, 'facets'), facet.name)}
                  />
                </div>
              ))}
            </div>
          </section>
        ) : (
          <FieldBlock
            key={field.name}
            field={field}
            id={`${idPrefix}-${field.name}`}
            value={root[field.name]}
            onValue={atKey(update, field.name)}
          />
        ),
      )}
    </div>
  );
}

function parse(raw: string): unknown {
  try {
    return JSON.parse(raw);
  } catch {
    return {};
  }
}

function FieldLabel({ field, htmlFor, as = 'label' }: { field: FormField; htmlFor?: string; as?: 'label' | 'legend' }) {
  const example = exampleText(field.example);
  const Tag = as;
  return (
    <>
      <Tag className="block text-xs font-semibold" {...(as === 'label' ? { htmlFor } : {})}>
        {field.label}
        {field.required ? (
          <span className="text-rose-700" aria-hidden="true"> *</span>
        ) : null}
        {field.required ? <span className="sr-only"> (required)</span> : null}
      </Tag>
      {field.help || example ? (
        <p className="mt-0.5 text-[11px] leading-relaxed text-[var(--muted)]">
          {field.help}
          {example && field.kind !== 'choice' && field.kind !== 'boolean' ? (
            <span className="block italic">e.g. {example}</span>
          ) : null}
        </p>
      ) : null}
    </>
  );
}

function FieldBlock({ field, id, value, onValue }: { field: FormField; id: string; value: unknown; onValue: OnValue }) {
  if (field.kind === 'group') {
    const members = field.fields ?? [];
    const current = isObject(value) ? value : {};
    return (
      <fieldset className="space-y-3 rounded-xl border border-[var(--line)] px-4 py-3">
        <FieldLabel field={field} as="legend" />
        <div className="grid gap-3 sm:grid-cols-2">
          {members.map((member) => (
            <div key={member.name} className={WIDE.includes(member.kind) ? 'sm:col-span-2' : undefined}>
              <FieldBlock
                field={member}
                id={`${id}-${member.name}`}
                value={current[member.name]}
                onValue={atKey(onValue, member.name)}
              />
            </div>
          ))}
        </div>
      </fieldset>
    );
  }

  if (field.kind === 'table') return <TableInput field={field} id={id} value={value} onValue={onValue} />;

  if (field.kind === 'list' && field.choices) {
    const chosen = asRows(value);
    return (
      <div role="group" aria-labelledby={`${id}-label`}>
        <span id={`${id}-label`} className="block text-xs font-semibold">{field.label}</span>
        {field.help ? <p className="mt-0.5 text-[11px] leading-relaxed text-[var(--muted)]">{field.help}</p> : null}
        <div className="mt-1.5 flex flex-wrap gap-4 text-xs font-semibold">
          {field.choices.map((choice) => (
            <label key={choice} className="flex items-center gap-1.5">
              <input
                type="checkbox"
                className="h-4 w-4"
                checked={chosen.includes(choice)}
                onChange={(event) => {
                  const on = event.target.checked;
                  // Kept in the order the choices are listed, whatever order they were ticked in.
                  onValue((previous: unknown) =>
                    (field.choices ?? []).filter((entry) => (entry === choice ? on : asRows(previous).includes(entry))),
                  );
                }}
              />
              {choice}
            </label>
          ))}
        </div>
      </div>
    );
  }

  if (field.kind === 'choice' && (field.choices?.length ?? 0) <= SEGMENTED_LIMIT) {
    return (
      <div role="radiogroup" aria-labelledby={`${id}-label`}>
        <span id={`${id}-label`} className="block text-xs font-semibold">
          {field.label}
          {field.required ? <span className="text-rose-700" aria-hidden="true"> *</span> : null}
          {field.required ? <span className="sr-only"> (required)</span> : null}
        </span>
        {field.help ? <p className="mt-0.5 text-[11px] leading-relaxed text-[var(--muted)]">{field.help}</p> : null}
        <div className="mt-1.5 inline-flex flex-wrap overflow-hidden rounded-lg border border-[var(--line)] text-xs font-semibold">
          {(field.choices ?? []).map((choice) => (
            <button
              key={choice}
              type="button"
              role="radio"
              aria-checked={value === choice}
              className={`border-r border-[var(--line)] px-3 py-1.5 last:border-r-0 ${
                value === choice ? 'bg-[var(--signal)] text-white' : 'bg-white text-[var(--ink)] hover:bg-slate-50'
              }`}
              onClick={() => onValue(value === choice && !field.required ? '' : choice)}
            >
              {choice}
            </button>
          ))}
        </div>
      </div>
    );
  }

  return (
    <div>
      <FieldLabel field={field} htmlFor={id} />
      <div className="mt-1">
        <Input field={field} id={id} value={value} onValue={onValue} />
      </div>
    </div>
  );
}

function Input({ field, id, value, onValue }: { field: FormField; id: string; value: unknown; onValue: OnValue }) {
  switch (field.kind) {
    case 'longText':
      return (
        <GrowingTextarea
          id={id}
          className="field resize-none overflow-hidden font-normal"
          value={asText(value)}
          maxLength={field.maxLength}
          aria-required={field.required}
          onChange={(event) => onValue(event.target.value)}
        />
      );
    case 'number':
      return (
        <input
          id={id}
          type="number"
          className="field font-normal"
          value={asText(value)}
          aria-required={field.required}
          onChange={(event) => onValue(fromText(event.target.value, field))}
        />
      );
    case 'date': {
      const text = asText(value);
      const isoOrEmpty = text === '' || /^\d{4}-\d{2}-\d{2}$/.test(text);
      return (
        <input
          id={id}
          type={isoOrEmpty ? 'date' : 'text'}
          className="field font-normal"
          value={text}
          aria-required={field.required}
          onChange={(event) => onValue(event.target.value)}
        />
      );
    }
    case 'choice':
      return (
        <select id={id} className="field font-normal" value={asText(value)} onChange={(event) => onValue(event.target.value)}>
          <option value="">{field.required ? 'Choose…' : 'Not set'}</option>
          {(field.choices ?? []).map((choice) => (
            <option key={choice} value={choice}>{choice}</option>
          ))}
        </select>
      );
    case 'boolean':
      return (
        <input
          id={id}
          type="checkbox"
          className="h-4 w-4"
          checked={value === true}
          onChange={(event) => onValue(event.target.checked)}
        />
      );
    case 'list':
      return <ListInput field={field} id={id} value={value} onValue={onValue} />;
    case 'map':
      return <MapInput id={id} value={value} onValue={onValue} />;
    case 'json':
      return <JsonInput id={id} value={value} onValue={onValue} />;
    default:
      return (
        <>
          <input
            id={id}
            className="field font-normal"
            value={asText(value)}
            maxLength={field.maxLength}
            aria-required={field.required}
            list={field.suggestions?.length ? `${id}-suggestions` : undefined}
            onChange={(event) => onValue(fromText(event.target.value, field))}
          />
          {field.suggestions?.length ? (
            <datalist id={`${id}-suggestions`}>
              {field.suggestions.map((suggestion) => (
                <option key={suggestion} value={suggestion} />
              ))}
            </datalist>
          ) : null}
        </>
      );
  }
}

function ListInput({ field, id, value, onValue }: { field: FormField; id: string; value: unknown; onValue: OnValue }) {
  const rows = Array.isArray(value) ? value : [];
  return (
    <div className="space-y-2">
      {rows.map((entry, index) => (
        <div key={index} className="flex gap-2">
          <input
            id={index === 0 ? id : `${id}-${index}`}
            aria-label={`${field.label} ${index + 1}`}
            className="field font-normal"
            value={asText(entry)}
            onChange={(event) => {
              const text = event.target.value;
              onValue((previous: unknown) => asRows(previous).map((row, rowIndex) => (rowIndex === index ? text : row)));
            }}
          />
          <button
            type="button"
            className="shrink-0 text-xs font-semibold text-[var(--muted)] hover:text-rose-700"
            aria-label={`Remove ${field.label} ${index + 1}`}
            disabled={field.minItems !== undefined && rows.length <= field.minItems}
            onClick={() => onValue((previous: unknown) => asRows(previous).filter((_, rowIndex) => rowIndex !== index))}
          >
            Remove
          </button>
        </div>
      ))}
      <button
        type="button"
        className="text-xs font-semibold text-[var(--signal)] hover:underline"
        onClick={() => onValue((previous: unknown) => [...asRows(previous), ''])}
      >
        + Add {singularLabel(field.label).toLowerCase()}
      </button>
    </div>
  );
}

function TableInput({ field, id, value, onValue }: { field: FormField; id: string; value: unknown; onValue: OnValue }) {
  const rows = Array.isArray(value) ? value : [];
  const columns = field.fields ?? [];
  const one = singularLabel(field.label).toLowerCase();
  return (
    <fieldset className="space-y-2">
      <FieldLabel field={field} as="legend" />
      {rows.length === 0 ? <p className="text-xs italic text-[var(--muted)]">None yet.</p> : null}
      {rows.map((row, index) => {
        const current = isObject(row) ? row : {};
        return (
          <div key={index} className="rounded-xl border border-[var(--line)] bg-white px-3 py-3">
            <div className="mb-2 flex items-center justify-between">
              <span className="text-[11px] font-semibold uppercase tracking-wide text-[var(--muted)]">
                {one} {index + 1}
              </span>
              <button
                type="button"
                className="text-xs font-semibold text-[var(--muted)] hover:text-rose-700"
                aria-label={`Remove ${one} ${index + 1}`}
                disabled={field.minItems !== undefined && rows.length <= field.minItems}
                onClick={() => onValue((previous: unknown) => asRows(previous).filter((_, rowIndex) => rowIndex !== index))}
              >
                Remove
              </button>
            </div>
            <div className={`grid gap-3 ${columns.length === 2 ? 'sm:grid-cols-[minmax(0,7rem)_minmax(0,1fr)]' : 'sm:grid-cols-2'}`}>
              {columns.map((column) => (
                <div key={column.name} className={WIDE.includes(column.kind) && columns.length !== 2 ? 'sm:col-span-2' : undefined}>
                  <FieldBlock
                    field={{ ...column, example: undefined, help: index === 0 ? column.help : undefined }}
                    id={`${id}-${index}-${column.name}`}
                    value={current[column.name]}
                    onValue={atCell(onValue, index, column.name)}
                  />
                </div>
              ))}
            </div>
          </div>
        );
      })}
      <button
        type="button"
        className="text-xs font-semibold text-[var(--signal)] hover:underline"
        onClick={() => onValue((previous: unknown) => [...asRows(previous), blankRow(field, asRows(previous))])}
      >
        + Add {one}
      </button>
    </fieldset>
  );
}

function MapInput({ id, value, onValue }: { id: string; value: unknown; onValue: OnValue }) {
  const entries = Object.entries(isObject(value) ? value : {});
  const [draft, setDraft] = useState<[string, string][]>(() => entries.map(([key, entry]) => [key, asText(entry)]));

  function emit(next: [string, string][]) {
    setDraft(next);
    const out: Obj = {};
    for (const [key, entry] of next) out[key] = entry;
    onValue(out);
  }

  return (
    <div className="space-y-2">
      {draft.map(([key, entry], index) => (
        <div key={index} className="grid grid-cols-[minmax(0,12rem)_minmax(0,1fr)_auto] gap-2">
          <input
            id={index === 0 ? id : undefined}
            aria-label={`Name ${index + 1}`}
            className="field font-normal"
            value={key}
            onChange={(event) => emit(draft.map((pair, i) => (i === index ? [event.target.value, pair[1]] : pair)))}
          />
          <input
            aria-label={`Value ${index + 1}`}
            className="field font-normal"
            value={entry}
            onChange={(event) => emit(draft.map((pair, i) => (i === index ? [pair[0], event.target.value] : pair)))}
          />
          <button
            type="button"
            className="text-xs font-semibold text-[var(--muted)] hover:text-rose-700"
            aria-label={`Remove ${key || `entry ${index + 1}`}`}
            onClick={() => emit(draft.filter((_, i) => i !== index))}
          >
            Remove
          </button>
        </div>
      ))}
      <button type="button" className="text-xs font-semibold text-[var(--signal)] hover:underline" onClick={() => emit([...draft, ['', '']])}>
        + Add a name and value
      </button>
    </div>
  );
}

function JsonInput({ id, value, onValue }: { id: string; value: unknown; onValue: OnValue }) {
  const [text, setText] = useState(() => (value === undefined ? '' : JSON.stringify(value, null, 2)));
  const [error, setError] = useState<string | null>(null);
  return (
    <div className="space-y-1">
      <textarea
        id={id}
        className="field min-h-20 font-mono text-xs"
        spellCheck={false}
        value={text}
        onChange={(event) => {
          setText(event.target.value);
          if (event.target.value.trim() === '') {
            setError(null);
            onValue(undefined);
            return;
          }
          try {
            onValue(JSON.parse(event.target.value));
            setError(null);
          } catch (problem) {
            setError(problem instanceof Error ? problem.message : 'Not valid JSON');
          }
        }}
      />
      <p className="text-[11px] text-[var(--muted)]">This part is entered as JSON.</p>
      {error ? <p className="text-[11px] text-rose-800" role="alert">Not valid JSON yet: {error}</p> : null}
    </div>
  );
}

