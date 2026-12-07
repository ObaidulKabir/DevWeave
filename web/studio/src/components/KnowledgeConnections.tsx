import { useMemo, useState } from 'react';
import { Link } from 'react-router-dom';
import { apiFetch } from '../lib/api';
import { describeEdge, useRelationPhrases, useRelationTypes, useTemplates, type RelationTypeView } from '../lib/catalogue';
import { knowledgeTypeLabel } from '../lib/content';
import { describeDetails, isSpecific, isSymmetric, optionKey, optionSentence, relationOptions, type RelationOption } from '../lib/relations';
import { formFromFields } from '../lib/schemaForm';
import type { KnowledgeItem, Relationship } from '../lib/types';
import { useWorkspace } from '../workspace/WorkspaceContext';
import { GuidedForm } from './GuidedForm';

const quiet = 'text-[var(--muted)] hover:underline disabled:opacity-50';

/**
 * What an item is connected to, read from its side, and where a person connects it, corrects a connection or removes
 * one. Correcting ends the old relationship and records another, so what the design said before stays readable.
 */
export function KnowledgeConnections({ item }: { item: KnowledgeItem }) {
  const { knowledge, relationships, live, busy } = useWorkspace();
  const phrases = useRelationPhrases();
  const types = useRelationTypes();
  const [open, setOpen] = useState<{ kind: 'connect' } | { kind: 'change' | 'remove'; id: string } | null>(null);
  const byId = useMemo(() => new Map(knowledge.map((entry) => [entry.id, entry])), [knowledge]);
  const edges = relationships.filter(
    (edge) => edge.status === 'Active' && (edge.sourceItemId === item.id || edge.targetItemId === item.id),
  );
  const close = () => setOpen(null);

  return (
    <div>
      {edges.length === 0 ? (
        <p className="text-sm text-[var(--muted)]">Not connected to anything yet.</p>
      ) : (
        <ul className="space-y-2 text-sm">
          {edges.map((edge) => {
            const outgoing = edge.sourceItemId === item.id;
            const otherId = outgoing ? edge.targetItemId : edge.sourceItemId;
            const other = byId.get(otherId);
            const name = other ? `${other.key} · ${other.title}` : otherId.slice(0, 8);
            const link = (
              <Link className="font-semibold text-[var(--signal)] hover:underline" to={`/knowledge?item=${otherId}`}>{name}</Link>
            );
            const { lead, trail } = describeEdge(edge.relationTypeCode, outgoing, phrases);
            const details = describeDetails(edge.relationTypeCode, edge.details, types);
            const here = open && open.kind !== 'connect' && open.id === edge.id ? open.kind : null;
            return (
              <li key={edge.id}>
                <div className="flex flex-wrap items-baseline justify-between gap-x-3 gap-y-1">
                  <span>{lead ? <>{lead} {link}</> : <>{link} {trail}</>}</span>
                  {live && !here ? (
                    <span className="flex gap-3 text-xs font-semibold">
                      {other ? (
                        <button type="button" className={quiet} disabled={busy} aria-label={`Change the connection to ${name}`} onClick={() => setOpen({ kind: 'change', id: edge.id })}>
                          Change
                        </button>
                      ) : null}
                      <button type="button" className={quiet} disabled={busy} aria-label={`Remove the connection to ${name}`} onClick={() => setOpen({ kind: 'remove', id: edge.id })}>
                        Remove
                      </button>
                    </span>
                  ) : null}
                </div>
                {details ? <p className="text-xs text-[var(--ink-soft)]">{details}</p> : null}
                {edge.rationale ? <p className="text-xs text-[var(--muted)]">Because: {edge.rationale}</p> : null}
                {here === 'remove' ? <RemoveForm edge={edge} name={name} onDone={close} /> : null}
                {here === 'change' && other ? <ConnectForm item={item} types={types} changing={edge} onDone={close} /> : null}
              </li>
            );
          })}
        </ul>
      )}
      {!live ? null : open?.kind === 'connect' ? (
        <ConnectForm item={item} types={types} onDone={close} />
      ) : (
        <button type="button" className="btn btn-ghost mt-3 text-xs" disabled={busy || types.length === 0} onClick={() => setOpen({ kind: 'connect' })}>
          Connect to another item
        </button>
      )}
    </div>
  );
}

function RemoveForm({ edge, name, onDone }: { edge: Relationship; name: string; onDone: () => void }) {
  const { tenantId, busy, run, refresh } = useWorkspace();
  const [reason, setReason] = useState('');

  async function remove() {
    const result = await run(() =>
      apiFetch(`/tenants/${tenantId}/relationships/${edge.id}/revoke`, {
        method: 'POST',
        body: JSON.stringify({ reason: reason.trim() || null }),
      }),
    );
    if (result === undefined) return;
    onDone();
    await refresh();
  }

  return (
    <div className="mt-2 rounded-lg border border-[var(--line)] bg-[var(--paper)] p-3">
      <label className="block text-xs font-semibold">
        Why is the connection to {name} wrong? (optional, kept in the audit log)
        <input className="field mt-1 w-full font-normal" value={reason} maxLength={1000} onChange={(event) => setReason(event.target.value)} />
      </label>
      <div className="mt-2 flex flex-wrap gap-2">
        <button type="button" className="btn btn-danger text-xs" disabled={busy} onClick={remove}>Remove connection</button>
        <button type="button" className="btn btn-ghost text-xs" onClick={onDone}>Keep it</button>
      </div>
    </div>
  );
}

/**
 * Connects this item to another: first the other item, then how, written out as a sentence from the relations that fit
 * the two. With `changing` it corrects that relationship instead.
 */
export function ConnectForm({
  item,
  types,
  changing,
  onDone,
}: {
  item: KnowledgeItem;
  types: RelationTypeView[];
  changing?: Relationship | null;
  onDone: () => void;
}) {
  const { tenantId, project, knowledge, relationships, busy, run, refresh } = useWorkspace();
  const templates = useTemplates();
  const changingOther = changing ? (changing.sourceItemId === item.id ? changing.targetItemId : changing.sourceItemId) : '';
  const [otherId, setOtherId] = useState(changingOther);
  const [choice, setChoice] = useState(changing ? `${changing.relationTypeCode}:${changing.sourceItemId === item.id ? 'out' : 'in'}` : '');
  const [details, setDetails] = useState(JSON.stringify(changing?.details ?? {}));
  const [rationale, setRationale] = useState(changing?.rationale ?? '');
  const [showGeneral, setShowGeneral] = useState(false);

  const typeName = (typeId: string) => templates.find((template) => template.typeId === typeId)?.name ?? knowledgeTypeLabel(typeId);
  const groups = useMemo(() => {
    const byType = new Map<string, KnowledgeItem[]>();
    for (const entry of knowledge) {
      if (relationOptions(types, item, entry, relationships).length === 0) continue;
      byType.set(entry.typeId, [...(byType.get(entry.typeId) ?? []), entry]);
    }
    return [...byType.entries()].map(([typeId, items]) => [typeId, items.sort((a, b) => a.key.localeCompare(b.key, undefined, { numeric: true }))] as const);
  }, [knowledge, types, item, relationships]);

  const other = knowledge.find((entry) => entry.id === otherId) ?? null;
  const options = useMemo(
    () => (other ? relationOptions(types, item, other, relationships, changing) : []),
    [types, item, other, relationships, changing],
  );
  const specific = options.filter((option) => isSpecific(option.type));
  const general = options.filter((option) => !isSpecific(option.type));
  const selected = options.find((option) => optionKey(option) === choice) ?? null;
  const generalOpen = showGeneral || specific.length === 0 || (selected !== null && !isSpecific(selected.type));
  const fields = selected?.type.details ?? [];
  const form = useMemo(() => formFromFields(fields), [fields]);

  function choose(option: RelationOption) {
    // Details belong to one relation; another relation has other fields.
    if (selected?.type.code !== option.type.code) {
      setDetails(JSON.stringify(changing?.relationTypeCode === option.type.code ? changing.details ?? {} : {}));
    }
    setChoice(optionKey(option));
  }

  async function save() {
    if (!project || !other || !selected) return;
    const [source, target] = selected.outgoing ? [item, other] : [other, item];
    const given = JSON.parse(details) as Record<string, unknown>;
    const result = await run(() =>
      apiFetch(`/tenants/${tenantId}/projects/${project.id}/relationships`, {
        method: 'POST',
        body: JSON.stringify({
          sourceItemId: source.id,
          targetItemId: target.id,
          relationTypeCode: selected.type.code,
          rationale: rationale.trim() || null,
          details: fields.length > 0 && Object.keys(given).length > 0 ? given : null,
          replacesRelationshipId: changing?.id ?? null,
        }),
      }),
    );
    if (result === undefined) return;
    onDone();
    await refresh();
  }

  const radio = (option: RelationOption) => {
    const { subject, words, object } = optionSentence(option, item, other!);
    return (
      <label key={optionKey(option)} className="flex cursor-pointer items-start gap-2 rounded-lg px-2 py-1.5 hover:bg-white">
        <input type="radio" name="relation" className="mt-1" checked={optionKey(option) === choice} onChange={() => choose(option)} />
        <span className="min-w-0 text-sm">
          {subject} <strong className="text-[var(--signal)]">{words}</strong> {object}
          {option.type.meaning ? (
            <span className="block text-xs text-[var(--muted)]">
              {/* The meaning is written from the source, which is the other item when the sentence is turned round. */}
              {option.outgoing || isSymmetric(option.type) ? '' : `Seen from ${other!.title}: `}
              {option.type.meaning}
            </span>
          ) : null}
        </span>
      </label>
    );
  };

  return (
    <form
      className="mt-3 space-y-4 rounded-xl border border-[var(--line)] bg-[var(--paper)] p-4"
      aria-label={changing ? 'Change this connection' : 'Connect to another item'}
      onSubmit={(event) => {
        event.preventDefault();
        void save();
      }}
    >
      {changing ? null : (
        <label className="block text-xs font-semibold">
          Which item?
          <select
            className="field mt-1 w-full font-normal"
            value={otherId}
            onChange={(event) => {
              setOtherId(event.target.value);
              setChoice('');
              setDetails('{}');
              setShowGeneral(false);
            }}
          >
            <option value="">Choose an item…</option>
            {groups.map(([typeId, entries]) => (
              <optgroup key={typeId} label={typeName(typeId)}>
                {entries.map((entry) => (
                  <option key={entry.id} value={entry.id}>
                    {entry.key} · {entry.title}{entry.id === item.id ? ' (this item)' : ''}
                  </option>
                ))}
              </optgroup>
            ))}
          </select>
        </label>
      )}

      {other ? (
        <fieldset>
          <legend className="text-xs font-semibold">How are they connected? Choose the most specific sentence that is true.</legend>
          <div className="mt-1">{specific.map(radio)}</div>
          {general.length === 0 ? null : generalOpen ? (
            <div className="mt-1 border-t border-[var(--line)] pt-1">{general.map(radio)}</div>
          ) : (
            <p className="mt-1 px-2 text-xs font-semibold">
              <button type="button" className="text-[var(--signal)] hover:underline" onClick={() => setShowGeneral(true)}>
                None of these? Show the general ones ({general.length})
              </button>
            </p>
          )}
        </fieldset>
      ) : null}

      {selected && fields.length > 0 ? (
        <div>
          <p className="text-xs font-semibold">What else is known about it? <span className="font-normal text-[var(--muted)]">(all optional)</span></p>
          <div className="mt-2">
            <GuidedForm key={selected.type.code} form={form} value={details} onChange={setDetails} idPrefix="relation-detail" />
          </div>
        </div>
      ) : null}

      {selected ? (
        <label className="block text-xs font-semibold">
          Why? <span className="font-normal text-[var(--muted)]">(optional, for when the two items do not make it obvious)</span>
          <textarea className="field mt-1 w-full font-normal" rows={2} value={rationale} maxLength={2000} onChange={(event) => setRationale(event.target.value)} />
        </label>
      ) : null}

      <div className="flex flex-wrap gap-2">
        <button type="submit" className="btn btn-primary text-xs" disabled={busy || !selected}>{changing ? 'Save the change' : 'Connect'}</button>
        <button type="button" className="btn btn-ghost text-xs" onClick={onDone}>Cancel</button>
      </div>
    </form>
  );
}
