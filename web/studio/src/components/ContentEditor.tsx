import { useEffect, useMemo, useState } from 'react';
import { useRelationPhrases, useSchemaDocument, useTemplate } from '../lib/catalogue';
import { parseContent } from '../lib/content';
import { buildForm, initialContent, isObject, missingRequired, unknownFields, type FormField } from '../lib/schemaForm';
import { GuidedForm } from './GuidedForm';
import { TemplateGuide } from './TemplateGuide';

/** Whether the form can show this content without losing anything. */
function formFits(form: FormField | null, raw: string): boolean {
  if (!form) return false;
  const parsed = parseContent(raw);
  if (!parsed.ok || !isObject(parsed.value)) return false;
  if (form.kind === 'map') return Object.values(parsed.value).every((entry) => entry === null || typeof entry !== 'object');
  return true;
}

/**
 * Edits revision content. The form is built from the schema the item is pinned to, labelled and explained by the
 * type's template, with the template's checklist and readiness beside it. The JSON editor stays available for
 * experts and for content the form cannot show. Blank content is replaced by the type's required fields, empty.
 * The server still validates against the schema.
 */
export function ContentEditor({
  typeId,
  schemaVersion,
  value,
  onChange,
}: {
  typeId: string;
  schemaVersion: string;
  value: string;
  onChange: (next: string) => void;
}) {
  const schema = useSchemaDocument(typeId, schemaVersion);
  const template = useTemplate(typeId);
  const phrases = useRelationPhrases();
  const form = useMemo(
    () => (schema.status === 'ready' ? buildForm(schema.value, template) : null),
    [schema, template],
  );
  const [mode, setMode] = useState<'form' | 'json'>('form');
  const parsed = parseContent(value);
  const fits = formFits(form, value);
  const useForm = mode === 'form' && fits && form !== null;

  // A new item starts from its type's required fields; when the type has no usable schema, from an empty object.
  useEffect(() => {
    if (value.trim() !== '' || schema.status === 'loading') return;
    onChange(JSON.stringify(form ? initialContent(form) : {}, null, 2));
  }, [value, schema.status, form, onChange]);

  const missing = useForm && parsed.ok ? missingRequired(parsed.value, form) : [];
  const extra = useForm && parsed.ok ? unknownFields(parsed.value, form) : [];

  return (
    <div className="space-y-3">
      <div className="flex items-center justify-between gap-3">
        <span className="text-xs font-semibold">
          Content{' '}
          <span className="font-normal text-[var(--muted)]">
            ({template ? template.name : typeId} v{schemaVersion}; checked against its schema when you save)
          </span>
        </span>
        {form ? (
          <div className="inline-flex overflow-hidden rounded-lg border border-[var(--line)] text-xs font-semibold" role="group" aria-label="Editor mode">
            {(['form', 'json'] as const).map((option) => (
              <button
                key={option}
                type="button"
                aria-pressed={mode === option}
                disabled={option === 'form' && !fits}
                title={option === 'form' && !fits ? 'Fix the JSON first: the form needs valid content.' : undefined}
                className={`px-3 py-1.5 disabled:opacity-50 ${mode === option ? 'bg-[var(--signal)] text-white' : 'bg-white text-[var(--ink)]'}`}
                onClick={() => setMode(option)}
              >
                {option === 'form' ? 'Fields' : 'JSON'}
              </button>
            ))}
          </div>
        ) : null}
      </div>

      <div className={template ? 'grid gap-4 lg:grid-cols-[minmax(0,1fr)_17rem]' : undefined}>
        <div className="min-w-0 space-y-3">
          {schema.status === 'loading' ? (
            <p className="text-xs text-[var(--muted)]" role="status">Loading the form for this type…</p>
          ) : useForm ? (
            <GuidedForm form={form} value={value} onChange={onChange} />
          ) : (
            <textarea
              aria-label="Revision content as JSON"
              className="field min-h-40 font-mono text-xs"
              spellCheck={false}
              value={value}
              onChange={(event) => onChange(event.target.value)}
            />
          )}

          {schema.status !== 'loading' && !form ? (
            <p className="text-xs text-[var(--muted)]">
              {schema.status === 'failed'
                ? 'The schema for this type could not be loaded, so the content is edited as JSON.'
                : 'This type has no fields the form can show, so its content is edited as JSON.'}
            </p>
          ) : null}

          {useForm && missing.length > 0 ? (
            <p className="rounded-lg bg-amber-50 px-3 py-2 text-xs text-amber-900" role="status">
              Still to fill in: {missing.join(', ')}.
            </p>
          ) : null}
          {useForm && extra.length > 0 ? (
            <p className="text-xs text-[var(--muted)]">
              Also kept as they are: {extra.join(', ')}. Switch to JSON to change them.
            </p>
          ) : null}
          {!useForm && schema.status !== 'loading' ? (
            parsed.ok ? (
              <p className="text-xs text-emerald-800">Valid JSON.</p>
            ) : (
              <p className="text-xs text-rose-800" role="alert">
                Not valid JSON yet: {parsed.error}
              </p>
            )
          ) : null}
        </div>

        {template ? <TemplateGuide template={template} phrases={phrases} itemVersion={schemaVersion} /> : null}
      </div>
    </div>
  );
}
