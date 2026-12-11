import { FormEvent, useEffect, useMemo, useRef, useState } from 'react';
import { useLocation, useSearchParams } from 'react-router-dom';
import { AgentPushCallout } from '../components/AgentPushCallout';
import { ConfirmDialog } from '../components/ConfirmDialog';
import { ContentEditor } from '../components/ContentEditor';
import { ContentView } from '../components/ContentView';
import { AgentBundle } from '../components/AgentBundle';
import { KnowledgeContext } from '../components/KnowledgeContext';
import { KnowledgeRelationBoard } from '../components/KnowledgeRelationBoard';
import { KnowledgeRelations } from './KnowledgeRelations';
import { KnowledgeKindMark } from '../components/KnowledgeKindMark';
import { KnowledgeQuestions } from '../components/KnowledgeQuestions';
import { EmptyState, Panel, Row } from '../components/Panel';
import { RevisionDiff } from '../components/RevisionDiff';
import { StateBadge, StateSentence } from '../components/StateBadge';
import { ApiError, apiFetch, describeFailure } from '../lib/api';
import { channelMessageCount } from '../lib/coordination';
import { useSchemaDocument, useTemplates } from '../lib/catalogue';
import { categoryRank, knowledgeKind } from '../lib/knowledgeKind';
import { describeItem } from '../lib/knowledgeStatus';
import { diffContent, knowledgeTypeLabel, sameContent } from '../lib/content';
import { formatWhen } from '../lib/format';
import { buildForm } from '../lib/schemaForm';
import { latestPerType, type SchemaChoice } from '../lib/useActiveSchemas';
import { usePrincipalLabels } from '../lib/usePrincipalLabels';
import type {
  KnowledgeItem,
  KnowledgeQuestion,
  KnowledgeRevision,
  PlanImportProposalSummary,
  ReviewDecision,
  SearchHit,
} from '../lib/types';
import { useWorkspace } from '../workspace/WorkspaceContext';

type Filter = 'review' | 'approved' | 'rejected' | 'all';
type Tab = 'read' | 'changes' | 'questions' | 'history';

const FILTERS: { id: Filter; label: string }[] = [
  { id: 'review', label: 'Needs review' },
  { id: 'approved', label: 'Approved' },
  { id: 'rejected', label: 'Rejected' },
  { id: 'all', label: 'All' },
];

function matchesFilter(item: KnowledgeItem, filter: Filter): boolean {
  if (filter === 'all') return true;
  if (filter === 'review') return item.state === 'Proposed' && Boolean(item.currentRevisionId);
  if (filter === 'approved') return item.state === 'Approved';
  return item.state === 'Rejected';
}

export function KnowledgePage() {
  const { tenantId, project, live, busy, run, knowledge, setKnowledge, channels } = useWorkspace();
  const postedMessages = useMemo(() => channelMessageCount(channels), [channels]);
  const [params, setParams] = useSearchParams();
  const { hash } = useLocation();
  const [filter, setFilter] = useState<Filter>('review');
  const [tab, setTab] = useState<Tab>('read');
  const [viewedId, setViewedId] = useState<string | null>(null);
  const [compareId, setCompareId] = useState<string | null>(null);
  const [search, setSearch] = useState('');
  const [hits, setHits] = useState<SearchHit[]>([]);
  const [schemas, setSchemas] = useState<SchemaChoice[]>([]);
  const templates = useTemplates();
  const [form, setForm] = useState({ key: '', title: '', description: '', typeId: 'plan.requirement', schemaVersion: '1.0' });
  // Blank until the editor fills in the item's required fields from its schema.
  const [editorContent, setEditorContent] = useState('');
  const [editorReason, setEditorReason] = useState('');
  const [editorOpen, setEditorOpen] = useState(false);
  const [migrateSchema, setMigrateSchema] = useState(false);
  const editorPanel = useRef<HTMLFormElement>(null);
  const [confirmApprove, setConfirmApprove] = useState(false);
  const [confirmReject, setConfirmReject] = useState(false);
  const [reviewComment, setReviewComment] = useState('');
  const [touchedReject, setTouchedReject] = useState(false);
  const [decisionError, setDecisionError] = useState<string | null>(null);
  const [revisions, setRevisions] = useState<KnowledgeRevision[]>([]);
  const [revisionsFailed, setRevisionsFailed] = useState(false);
  const [revisionAttempt, setRevisionAttempt] = useState(0);
  const [reviews, setReviews] = useState<ReviewDecision[]>([]);
  const [reviewsFailed, setReviewsFailed] = useState(false);
  const decisionPanel = useRef<HTMLElement>(null);
  const [notice, setNotice] = useState<string | null>(null);
  const [pendingPlanImports, setPendingPlanImports] = useState(0);
  const labelOf = usePrincipalLabels();
  const [questions, setQuestions] = useState<KnowledgeQuestion[]>([]);
  const [projectQuestions, setProjectQuestions] = useState<KnowledgeQuestion[]>([]);
  const [askField, setAskField] = useState('');

  const selectedId = params.get('item');
  const selected = knowledge.find((item) => item.id === selectedId) ?? null;
  // The selected item's fields, labelled as its template names them, for reading its content.
  const selectedSchema = useSchemaDocument(selected?.typeId, selected?.schemaVersion);
  const readForm = useMemo(
    () =>
      selectedSchema.status === 'ready'
        ? buildForm(selectedSchema.value, templates.find((template) => template.typeId === selected?.typeId) ?? null)
        : null,
    [selectedSchema, templates, selected?.typeId],
  );
  const chosenTemplate = templates.find((template) => template.typeId === form.typeId) ?? null;
  const selectedTemplate = templates.find((template) => template.typeId === selected?.typeId) ?? null;
  const typeName = (typeId: string) => templates.find((template) => template.typeId === typeId)?.name ?? knowledgeTypeLabel(typeId);
  const typeGroups = useMemo(() => {
    const groups = new Map<string, { value: string; label: string }[]>();
    for (const schema of schemas) {
      const template = templates.find((entry) => entry.typeId === schema.namespace);
      const group = template?.category ?? 'Other types';
      const option = {
        value: `${schema.namespace}@${schema.version}`,
        label: template ? `${template.name} (${schema.namespace} v${schema.version})` : `${schema.namespace} · v${schema.version}`,
      };
      groups.set(group, [...(groups.get(group) ?? []), option]);
    }
    // Categories in the catalogue's order, then types without a template.
    const rank = (group: string) => (group === 'Other types' ? templates.length : templates.findIndex((entry) => entry.category === group));
    return [...groups.entries()]
      .sort(([a], [b]) => rank(a) - rank(b))
      .map(([group, options]) => ({ group, options: options.sort((x, y) => x.label.localeCompare(y.label)) }));
  }, [schemas, templates]);

  const counts = useMemo(
    () => ({
      review: knowledge.filter((item) => matchesFilter(item, 'review')).length,
      approved: knowledge.filter((item) => matchesFilter(item, 'approved')).length,
      rejected: knowledge.filter((item) => matchesFilter(item, 'rejected')).length,
      all: knowledge.length,
    }),
    [knowledge],
  );
  const visible = knowledge.filter((item) => matchesFilter(item, filter));
  const visibleGroups = useMemo(() => {
    const buckets = new Map<string, KnowledgeItem[]>();
    for (const item of visible) {
      const category = knowledgeKind(item.typeId, templates).category;
      buckets.set(category, [...(buckets.get(category) ?? []), item]);
    }
    return [...buckets.entries()].sort(([left], [right]) => categoryRank(left) - categoryRank(right));
  }, [visible, templates]);

  function select(id: string | null) {
    const next = new URLSearchParams(params);
    if (id) next.set('item', id);
    else next.delete('item');
    setParams(next, { replace: true });
    setViewedId(null);
    setCompareId(null);
    setTab('read');
    setReviewComment('');
    setTouchedReject(false);
    setDecisionError(null);
    setAskField('');
    setNotice(null);
  }

  // Open the first item that needs review when nothing is chosen, so a reviewer lands on work rather than an empty pane.
  // A link to the relations section is a request to read connections, so it does not also open an item.
  useEffect(() => {
    if (hash === '#relations' || selectedId || knowledge.length === 0) return;
    const first = knowledge.find((item) => matchesFilter(item, 'review')) ?? knowledge[0];
    select(first.id);
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [knowledge, selectedId, hash]);

  // The board above this section grows once the project loads, so scroll again when the items arrive.
  useEffect(() => {
    if (hash !== '#relations') return;
    document.getElementById('relations')?.scrollIntoView({ block: 'start' });
  }, [hash, project?.id, knowledge.length > 0]);

  useEffect(() => {
    apiFetch<SchemaChoice[]>('/schemas/discover')
      .then((list) => {
        const loaded = Array.isArray(list) ? latestPerType(list) : [];
        setSchemas(loaded);
        setForm((current) => {
          if (current.typeId !== 'plan.requirement') return current;
          const canonical = loaded.find((schema) => schema.namespace === 'requirements.functional')
            ?? loaded.find((schema) => schema.namespace.startsWith('requirements.'));
          return canonical
            ? { ...current, typeId: canonical.namespace, schemaVersion: canonical.version }
            : current;
        });
      })
      .catch(() => setSchemas([]));
  }, []);

  useEffect(() => {
    let cancelled = false;
    if (!live || !tenantId || !project) {
      setPendingPlanImports(0);
      return;
    }
    apiFetch<PlanImportProposalSummary[]>(
      `/tenants/${tenantId}/projects/${project.id}/plan-import-proposals/`,
    )
      .then((rows) => {
        if (!cancelled) {
          setPendingPlanImports(
            (Array.isArray(rows) ? rows : []).filter((row) => row.status === 'Proposed').length,
          );
        }
      })
      .catch(() => {
        if (!cancelled) setPendingPlanImports(0);
      });
    return () => {
      cancelled = true;
    };
  }, [live, tenantId, project]);

  useEffect(() => {
    if (!tenantId || !selected) {
      setRevisions([]);
      setRevisionsFailed(false);
      setReviews([]);
      setReviewsFailed(false);
      return;
    }
    let cancelled = false;
    setRevisionsFailed(false);
    // Reviews are history. A failure there must not hide the revision, or the decision has nothing to act on.
    apiFetch<KnowledgeRevision[]>(`/tenants/${tenantId}/knowledge/${selected.id}/revisions`)
      .then((nextRevisions) => {
        if (cancelled) return;
        const list = Array.isArray(nextRevisions) ? nextRevisions : [];
        setRevisions([...list].sort((a, b) => a.revisionNumber - b.revisionNumber));
        setRevisionsFailed(false);
      })
      .catch(() => {
        if (cancelled) return;
        setRevisions([]);
        setRevisionsFailed(true);
      });
    apiFetch<ReviewDecision[]>(`/tenants/${tenantId}/knowledge/${selected.id}/reviews`)
      .then((nextReviews) => {
        if (cancelled) return;
        setReviews(Array.isArray(nextReviews) ? nextReviews : []);
        setReviewsFailed(false);
      })
      .catch(() => {
        if (cancelled) return;
        setReviews([]);
        setReviewsFailed(true);
      });
    return () => {
      cancelled = true;
    };
  }, [tenantId, selected?.id, selected?.currentRevisionId, selected?.state, revisionAttempt]);

  // Questions: this item's thread, and the project's, which the queue uses to show where an answer is waiting.
  const itemBase = tenantId && selected ? `/tenants/${tenantId}/knowledge/${selected.id}/questions` : null;
  const projectQuestionsPath = tenantId && project ? `/tenants/${tenantId}/projects/${project.id}/knowledge-questions` : null;

  async function loadQuestions() {
    if (!live) return;
    const [forItem, forProject] = await Promise.all([
      itemBase ? apiFetch<KnowledgeQuestion[]>(itemBase).catch(() => null) : Promise.resolve(null),
      projectQuestionsPath ? apiFetch<KnowledgeQuestion[]>(projectQuestionsPath).catch(() => null) : Promise.resolve(null),
    ]);
    if (forItem) setQuestions(forItem);
    if (forProject) setProjectQuestions(forProject);
  }

  useEffect(() => {
    if (!live) {
      setQuestions([]);
      setProjectQuestions([]);
      return;
    }
    setQuestions([]);
    void loadQuestions();
    // Reload when the item changes, and when a new revision or decision may have changed what is being asked about.
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [live, itemBase, projectQuestionsPath, selected?.currentRevisionId]);

  const questionCounts = useMemo(() => {
    const counts = new Map<string, { open: number; answered: number }>();
    for (const q of projectQuestions) {
      const entry = counts.get(q.knowledgeItemId) ?? { open: 0, answered: 0 };
      if (q.status === 'Open') entry.open += 1;
      if (q.status === 'Answered') entry.answered += 1;
      counts.set(q.knowledgeItemId, entry);
    }
    return counts;
  }, [projectQuestions]);
  const openQuestions = questions.filter((q) => q.status === 'Open').length;

  async function askQuestion(field: string, text: string): Promise<boolean> {
    if (!itemBase) return false;
    const created = await run(() =>
      apiFetch<KnowledgeQuestion>(itemBase, { method: 'POST', body: JSON.stringify({ field: field || null, text }) }),
    );
    if (!created) return false;
    setAskField('');
    setNotice('Question sent. The agent answers here the next time it checks in; you can keep reviewing meanwhile.');
    await loadQuestions();
    return true;
  }

  async function withdrawQuestion(question: KnowledgeQuestion) {
    if (!itemBase) return;
    const result = await run(() => apiFetch<KnowledgeQuestion>(`${itemBase}/${question.id}/withdraw`, { method: 'POST' }));
    if (result) await loadQuestions();
  }

  // Whether the DevWeave assistant can answer a waiting question now, instead of the designing agent later.
  const [assistantEnabled, setAssistantEnabled] = useState(false);
  useEffect(() => {
    if (!live || !tenantId) {
      setAssistantEnabled(false);
      return;
    }
    let cancelled = false;
    apiFetch<{ enabled?: boolean }>(`/tenants/${tenantId}/assistant/settings`)
      .then((settings) => {
        if (!cancelled) setAssistantEnabled(Boolean(settings?.enabled));
      })
      .catch(() => {
        if (!cancelled) setAssistantEnabled(false);
      });
    return () => {
      cancelled = true;
    };
  }, [live, tenantId]);

  async function answerWithAssistant(question: KnowledgeQuestion) {
    if (!itemBase) return;
    const answered = await run(() =>
      apiFetch<KnowledgeQuestion>(`${itemBase}/${question.id}/assistant-answer`, { method: 'POST' }),
    );
    if (!answered) return;
    setNotice('The DevWeave assistant answered. Its answer never changes the item, so you still decide.');
    await loadQuestions();
  }

  const current = revisions.find((entry) => entry.id === selected?.currentRevisionId) ?? null;
  const viewed = revisions.find((entry) => entry.id === viewedId) ?? current;
  const viewingOlder = Boolean(viewed && current && viewed.id !== current.id);

  // Default comparison: the last revision a human approved (what they already agreed to), else the one before.
  const lastApprovedBefore = useMemo(() => {
    if (!viewed) return null;
    const approvedNumbers = reviews
      .filter((entry) => entry.decision === 'Approved' && entry.revisionNumber < viewed.revisionNumber)
      .map((entry) => entry.revisionNumber);
    if (approvedNumbers.length === 0) return null;
    const best = Math.max(...approvedNumbers);
    return revisions.find((entry) => entry.revisionNumber === best) ?? null;
  }, [reviews, revisions, viewed]);
  const previous = viewed ? revisions.filter((entry) => entry.revisionNumber < viewed.revisionNumber).at(-1) ?? null : null;
  const baseline = revisions.find((entry) => entry.id === compareId) ?? lastApprovedBefore ?? previous;
  const changes = viewed && baseline ? diffContent(baseline.content, viewed.content) : null;
  const olderRevisions = viewed ? revisions.filter((entry) => entry.revisionNumber < viewed.revisionNumber) : [];

  const nextToReview = knowledge.find((item) => matchesFilter(item, 'review') && item.id !== selected?.id) ?? null;
  const awaitingDecision = selected?.state === 'Proposed' && Boolean(selected.currentRevisionId);
  const canDecide = live && !busy && awaitingDecision && !viewingOlder && !revisionsFailed && Boolean(current);
  const rejectMissingReason = touchedReject && !reviewComment.trim();
  const unchanged = Boolean(current && sameContent(editorContent, current.content) && !migrateSchema);
  const latestSchema = selected ? schemas.find((schema) => schema.namespace === selected.typeId) : undefined;
  const newerSchema = latestSchema && selected && latestSchema.version !== selected.schemaVersion ? latestSchema : undefined;
  const editorSchemaVersion = migrateSchema && newerSchema ? newerSchema.version : selected?.schemaVersion ?? '';

  async function createItem(event: FormEvent) {
    event.preventDefault();
    if (!tenantId || !project) return;
    const created = await run(() =>
      apiFetch<KnowledgeItem>(`/tenants/${tenantId}/projects/${project.id}/knowledge`, {
        method: 'POST',
        body: JSON.stringify({
          key: form.key,
          title: form.title,
          description: form.description.trim() || null,
          classification: 'Internal',
          representationKind: 'StructuredData',
          typeId: form.typeId,
          schemaVersion: form.schemaVersion,
          createdBy: '00000000-0000-0000-0000-000000000000',
        }),
      }),
    );
    if (created) {
      setKnowledge((list) => [created, ...list]);
      setFilter('all');
      select(created.id);
      setEditorContent('');
      setEditorOpen(true);
      setForm((value) => ({ ...value, key: '', title: '', description: '' }));
      setNotice('Item created. Add its first revision below.');
    }
  }

  async function saveRevision(event: FormEvent) {
    event.preventDefault();
    if (!tenantId || !selected) return;
    const created = await run(() =>
      apiFetch<KnowledgeRevision>(`/tenants/${tenantId}/knowledge/${selected.id}/revisions`, {
        method: 'POST',
        body: JSON.stringify({
          expectedCurrentRevisionNumber: selected.currentRevisionNumber,
          schemaVersion: migrateSchema && newerSchema ? newerSchema.version : selected.schemaVersion,
          content: editorContent,
          actor: '00000000-0000-0000-0000-000000000000',
          reason: editorReason,
          sourceReference: null,
          supersededRevisionId: null,
          migrateSchema: Boolean(migrateSchema && newerSchema),
        }),
      }),
    );
    if (created) {
      setKnowledge((list) =>
        list.map((item) =>
          item.id === selected.id
            ? { ...item, currentRevisionId: created.id, currentRevisionNumber: created.revisionNumber, state: 'Proposed', reviewState: 'Pending' }
            : item,
        ),
      );
      setViewedId(null);
      setEditorOpen(false);
      setEditorReason('');
      setTab('changes');
      setNotice(`Saved revision ${created.revisionNumber}. It now needs review.`);
    }
  }

  function startEdit() {
    setEditorContent(current ? current.content : '');
    setMigrateSchema(false);
    setEditorOpen(true);
  }

  // The editor used to open at the bottom of the page, below the fold, so the button looked as if it did nothing.
  useEffect(() => {
    if (!editorOpen) return;
    editorPanel.current?.scrollIntoView({ behavior: 'smooth', block: 'start' });
  }, [editorOpen, selected?.id]);

  async function runSearch(event: FormEvent) {
    event.preventDefault();
    if (!tenantId || !project || !search.trim()) return;
    const result = await run(() =>
      apiFetch<{ items?: SearchHit[]; Items?: SearchHit[] }>(`/tenants/${tenantId}/projects/${project.id}/search`, {
        method: 'POST',
        body: JSON.stringify({ text: search, limit: 20 }),
      }),
    );
    if (result) setHits(result.items ?? result.Items ?? []);
  }

  useEffect(() => {
    if (!decisionError) return;
    decisionPanel.current?.scrollIntoView?.({ behavior: 'smooth', block: 'nearest' });
  }, [decisionError]);

  async function decide(decision: 'approve' | 'reject') {
    if (!tenantId || !selected?.currentRevisionId) {
      setDecisionError('This revision cannot be approved until it has loaded.');
      return;
    }
    const itemId = selected.id;
    const revisionId = selected.currentRevisionId;
    const decidedNumber = selected.currentRevisionNumber;
    setDecisionError(null);
    let failure: string | null = null;
    let status = 0;
    try {
      const updated = await run(async () => {
        try {
          return await apiFetch<KnowledgeItem>(`/tenants/${tenantId}/knowledge/${itemId}/${decision}`, {
            method: 'POST',
            // The decision names the exact revision that was read; the server refuses it if the item has moved on.
            body: JSON.stringify({ revisionId, comment: reviewComment.trim() || null }),
          });
        } catch (err) {
          failure = err instanceof ApiError ? describeFailure(err) : 'The decision was not saved.';
          status = err instanceof ApiError ? err.status : 0;
          throw err;
        }
      });
      if (!updated?.id) {
        setDecisionError(failure ?? 'The decision was not saved.');
      } else {
        setConfirmApprove(false);
        setConfirmReject(false);
        setKnowledge((list) => list.map((item) => (item.id === updated.id ? updated : item)));
        setReviewComment('');
        setTouchedReject(false);
        setNotice(`Revision ${decidedNumber} ${decision === 'approve' ? 'approved' : 'rejected'}.`);
      }
    } catch (err) {
      if (!failure) {
        failure = err instanceof ApiError ? describeFailure(err) : 'The decision was not saved.';
        status = err instanceof ApiError ? err.status : 0;
      }
      setDecisionError(failure);
    }
    // A conflict means the revision on screen is no longer the one the server will accept. Reload it and
    // close the dialog so the next confirmation is of the revision now on screen.
    if (failure && status === 409) {
      setConfirmApprove(false);
      setConfirmReject(false);
      const fresh = await apiFetch<KnowledgeItem>(`/tenants/${tenantId}/knowledge/${itemId}`).catch(() => null);
      if (fresh?.id) setKnowledge((list) => list.map((item) => (item.id === fresh.id ? fresh : item)));
    }
  }

  return (
    <div className="space-y-5">
      <header className="flex flex-wrap items-end justify-between gap-3">
        <div>
          <p className="text-[11px] font-semibold uppercase tracking-[0.18em] text-[var(--signal)]">Plan · Knowledge &amp; review</p>
          <h2 className="font-display mt-1 text-2xl font-bold">What the project knows, how it connects, and what still needs a decision</h2>
        </div>
        <form onSubmit={runSearch} className="flex w-full gap-2 sm:w-auto">
          <label className="sr-only" htmlFor="knowledge-search">Search knowledge</label>
          <input id="knowledge-search" className="field sm:w-72" value={search} onChange={(e) => setSearch(e.target.value)} placeholder="Search project knowledge…" />
          <button className="btn btn-ghost" disabled={!live || busy}>Search</button>
        </form>
      </header>

      <details className="panel rounded-2xl px-5 py-3 text-sm">
        <summary className="cursor-pointer font-semibold">How this works</summary>
        <p className="mt-2 max-w-3xl leading-relaxed text-[var(--muted)]">
          Each requirement, constraint, decision or success criterion is its own typed item with a stable key. Edits never overwrite:
          they add a numbered revision, and that resets review. Approving means a person accepted that exact revision as the plan; it
          does not prove the work is done. Relations connect two of those items. A relation type must be registered and active, and
          it may only join the item types it allows. This space holds planning information, not source code or credentials.
        </p>
      </details>

      <AgentPushCallout pendingPlanImports={pendingPlanImports} channelMessageCount={postedMessages} />

      <KnowledgeRelationBoard
        onOpen={(id) => {
          setFilter('all');
          select(id);
        }}
      />
      <KnowledgeRelations />

      {hits.length > 0 ? (
        <Panel title="Search results" subtitle="Only results you are allowed to see.">
          <div className="divide-y divide-[var(--line)]">
            {hits.map((hit) => (
              <Row
                key={`${hit.itemId}-${hit.revisionId}`}
                title={hit.title}
                subtitle={`${knowledgeKind(hit.typeId, templates).category} · ${typeName(hit.typeId)} · ${hit.lifecycle}/${hit.review}/${hit.verification}`}
                onClick={() => {
                  setFilter('all');
                  select(hit.itemId);
                }}
              />
            ))}
          </div>
        </Panel>
      ) : null}

      <div className="grid gap-5 lg:grid-cols-[minmax(280px,0.8fr)_1.6fr]">
        {/* ---- Queue ---- */}
        <div className="min-w-0 space-y-4">
          <section className="panel overflow-hidden rounded-2xl" aria-labelledby="queue-title">
            <header className="border-b border-[var(--line)] px-4 py-3">
              <h3 id="queue-title" className="font-display text-base font-bold">Review queue</h3>
              <div className="mt-3 flex flex-wrap gap-1.5" role="tablist" aria-label="Filter items">
                {FILTERS.map(({ id, label }) => (
                  <button
                    key={id}
                    type="button"
                    role="tab"
                    aria-selected={filter === id}
                    onClick={() => setFilter(id)}
                    className={`rounded-full border px-3 py-1 text-xs font-semibold ${
                      filter === id ? 'border-[var(--signal)] bg-[var(--signal)] text-white' : 'border-[var(--line)] bg-white hover:bg-slate-50'
                    }`}
                  >
                    {label} <span className="opacity-70">{counts[id]}</span>
                  </button>
                ))}
              </div>
            </header>
            {visible.length === 0 ? (
              <EmptyState
                label={
                  knowledge.length === 0 && postedMessages > 0
                    ? 'No published knowledge. Agent Knowledge/Relations/Work messages are on Coordination until Plan review.'
                    : filter === 'review'
                      ? 'Nothing is waiting for review. 🎉'
                      : 'No items in this view.'
                }
              />
            ) : (
              <div className="max-h-[36rem] overflow-auto">
                {visibleGroups.map(([category, items]) => (
                  <section key={category} aria-label={category}>
                    <h4 className="sticky top-0 z-10 flex items-center gap-2 border-b border-[var(--line)] bg-[var(--paper)] px-4 py-2 text-[11px] font-semibold uppercase tracking-wide text-[var(--ink)]">
                      <span className="h-2.5 w-2.5 rounded-full" style={{ backgroundColor: knowledgeKind(items[0].typeId, templates).accent }} aria-hidden="true" />
                      {category}
                      <span className="font-normal normal-case tracking-normal text-[var(--muted)]">{items.length}</span>
                    </h4>
                    <ul className="divide-y divide-[var(--line)]">
                      {items.map((item) => {
                        const kind = knowledgeKind(item.typeId, templates);
                        return (
                          <li key={item.id}>
                            <button
                              type="button"
                              aria-current={selected?.id === item.id ? 'true' : undefined}
                              onClick={() => select(item.id)}
                              className={`block w-full border-l-4 px-4 py-3 text-left hover:bg-white/80 ${kind.band} ${selected?.id === item.id ? 'bg-teal-50/70' : ''}`}
                            >
                              <div className="flex items-center justify-between gap-2">
                                <span className="font-mono text-[11px] text-[var(--muted)]">{item.key} · rev {item.currentRevisionNumber}</span>
                                <StateBadge value={item.state} />
                              </div>
                              <p className="mt-1 text-sm font-semibold leading-snug">{item.title}</p>
                              {item.description ? (
                                <p className="mt-1 line-clamp-2 text-[11px] leading-relaxed text-[var(--muted)]">{item.description}</p>
                              ) : null}
                              <p className="mt-1.5">
                                <KnowledgeKindMark typeId={item.typeId} templates={templates} />
                              </p>
                              {questionCounts.get(item.id)?.open || questionCounts.get(item.id)?.answered ? (
                                <p className="mt-1 text-[11px] font-semibold">
                                  {questionCounts.get(item.id)?.open ? (
                                    <span className="text-amber-800">{questionCounts.get(item.id)?.open} {questionCounts.get(item.id)?.open === 1 ? 'question' : 'questions'} waiting for the agent</span>
                                  ) : null}
                                  {questionCounts.get(item.id)?.open && questionCounts.get(item.id)?.answered ? <span className="text-[var(--muted)]"> · </span> : null}
                                  {questionCounts.get(item.id)?.answered ? (
                                    <span className="text-teal-800">{questionCounts.get(item.id)?.answered} answered</span>
                                  ) : null}
                                </p>
                              ) : null}
                            </button>
                          </li>
                        );
                      })}
                    </ul>
                  </section>
                ))}
              </div>
            )}
          </section>

          <details className="panel rounded-2xl">
            <summary className="cursor-pointer px-4 py-3 text-sm font-semibold">
              Change the design yourself: add a knowledge item
              <span className="mt-0.5 block text-xs font-normal text-[var(--muted)]">Agents design and push knowledge. Open this only to add an item you decide on.</span>
            </summary>
            <form onSubmit={createItem} className="space-y-3 border-t border-[var(--line)] p-4">
              <label className="block space-y-1 text-xs font-semibold" htmlFor="knowledge-key">
                <span>Key <span className="font-normal text-[var(--muted)]">(unique in this project)</span></span>
                <input id="knowledge-key" required className="field" placeholder="K-02" value={form.key} onChange={(e) => setForm({ ...form, key: e.target.value })} />
              </label>
              <label className="block space-y-1 text-xs font-semibold" htmlFor="knowledge-title">
                <span>Title <span className="font-normal text-[var(--muted)]">(a claim a person can approve)</span></span>
                <input id="knowledge-title" required className="field" placeholder="A task must have a non-empty title" value={form.title} onChange={(e) => setForm({ ...form, title: e.target.value })} />
              </label>
              <label className="block space-y-1 text-xs font-semibold" htmlFor="knowledge-description">
                <span>Details <span className="font-normal text-[var(--muted)]">(optional context for reviewers)</span></span>
                <textarea
                  id="knowledge-description"
                  className="field min-h-20"
                  placeholder="Why this item exists, who it serves, and what a reviewer should look for."
                  value={form.description}
                  onChange={(e) => setForm({ ...form, description: e.target.value })}
                />
              </label>
              {schemas.length > 0 ? (
                <label className="block space-y-1 text-xs font-semibold" htmlFor="knowledge-type">
                  <span>Type</span>
                  <select
                    id="knowledge-type"
                    className="field"
                    value={`${form.typeId}@${form.schemaVersion}`}
                    onChange={(e) => {
                      const [typeId, schemaVersion] = e.target.value.split('@');
                      setForm({ ...form, typeId, schemaVersion });
                    }}
                  >
                    {!schemas.some((s) => s.namespace === form.typeId && s.version === form.schemaVersion) ? (
                      <option value={`${form.typeId}@${form.schemaVersion}`}>{form.typeId} v{form.schemaVersion}</option>
                    ) : null}
                    {typeGroups.map(({ group, options }) => (
                      <optgroup key={group} label={group}>
                        {options.map((option) => (
                          <option key={option.value} value={option.value}>{option.label}</option>
                        ))}
                      </optgroup>
                    ))}
                  </select>
                  {chosenTemplate ? (
                    <span className="block text-[11px] font-normal leading-relaxed text-[var(--muted)]">
                      {chosenTemplate.useFor}
                      {chosenTemplate.notFor ? <> Not for: {chosenTemplate.notFor}</> : null}
                    </span>
                  ) : null}
                </label>
              ) : (
                <div className="grid gap-3 sm:grid-cols-[2fr_1fr]">
                  <label className="block space-y-1 text-xs font-semibold" htmlFor="knowledge-type">
                    <span>Published type ID</span>
                    <input id="knowledge-type" required className="field" value={form.typeId} onChange={(e) => setForm({ ...form, typeId: e.target.value })} />
                  </label>
                  <label className="block space-y-1 text-xs font-semibold" htmlFor="knowledge-schema">
                    <span>Schema version</span>
                    <input id="knowledge-schema" required className="field" value={form.schemaVersion} onChange={(e) => setForm({ ...form, schemaVersion: e.target.value })} />
                  </label>
                </div>
              )}
              <button className="btn btn-primary" disabled={!live || busy}>Create item</button>
            </form>
          </details>
        </div>

        {/* ---- Workbench ---- */}
        <div className="min-w-0 space-y-4">
          {notice ? (
            <p className="rounded-xl border border-teal-200 bg-teal-50 px-4 py-2 text-sm text-teal-900" role="status">{notice}</p>
          ) : null}

          {!selected ? (
            <section className="panel rounded-2xl">
              <EmptyState label="Choose an item from the queue to read and review it." />
            </section>
          ) : (
            <>
              <section className="panel rounded-2xl p-5" aria-labelledby="item-title">
                <div className="flex flex-wrap items-start justify-between gap-3">
                  <div className="min-w-0">
                    <div className="flex flex-wrap items-center gap-2" title={`${selected.typeId} v${selected.schemaVersion}`}>
                      <span className="font-mono text-xs text-[var(--muted)]">{selected.key}</span>
                      <KnowledgeKindMark typeId={selected.typeId} templates={templates} />
                    </div>
                    <h3 id="item-title" className="font-display mt-1 text-xl font-bold leading-snug">{selected.title}</h3>
                  </div>
                  <button type="button" className="btn btn-ghost" onClick={startEdit} disabled={!live || busy}>Edit this item</button>
                </div>
                <div className="mt-2 text-sm">
                  <StateSentence {...describeItem(selected)} />
                </div>
                {selected.description?.trim() ? (
                  <section className="mt-4 rounded-xl border border-[var(--line)] bg-[var(--paper)] px-4 py-3" aria-labelledby="item-details-title">
                    <h4 id="item-details-title" className="text-xs font-semibold uppercase tracking-wide text-[var(--muted)]">In short</h4>
                    <p className="mt-2 whitespace-pre-wrap text-sm leading-relaxed text-[var(--ink)]">{selected.description}</p>
                  </section>
                ) : null}
                {selectedTemplate ? (
                  <p className="mt-3 text-xs leading-relaxed text-[var(--muted)]">
                    <span className="font-semibold text-[var(--ink)]">What {/^[aeiou]/i.test(selectedTemplate.name) ? 'an' : 'a'} {selectedTemplate.name.toLowerCase()} is:</span> {selectedTemplate.useFor}
                  </p>
                ) : null}

                {revisions.length > 0 ? (
                  <div className="mt-4 flex flex-wrap items-center gap-3 text-xs">
                    <label className="font-semibold" htmlFor="revision-picker">Viewing</label>
                    <select
                      id="revision-picker"
                      className="field w-auto py-1.5 text-xs"
                      value={viewed?.id ?? ''}
                      onChange={(e) => {
                        setViewedId(e.target.value);
                        setCompareId(null);
                      }}
                    >
                      {[...revisions].reverse().map((entry) => (
                        <option key={entry.id} value={entry.id}>
                          Revision {entry.revisionNumber}{entry.id === current?.id ? ' (current)' : ''} · {formatWhen(entry.recordedAt)}
                        </option>
                      ))}
                    </select>
                    {viewed ? <span className="text-[var(--muted)]">by {labelOf(viewed.actor)} — “{viewed.reason}”</span> : null}
                  </div>
                ) : null}
                {viewingOlder && current ? (
                  <p className="mt-3 rounded-lg bg-amber-50 px-3 py-2 text-xs text-amber-900" role="alert">
                    You are reading an older revision. Decisions apply to the current revision ({current.revisionNumber}).{' '}
                    <button className="font-semibold underline" onClick={() => setViewedId(null)}>Switch to current</button>
                  </p>
                ) : null}
              </section>

              {editorOpen ? (
                <form ref={editorPanel} onSubmit={saveRevision} className="panel scroll-mt-6 space-y-4 rounded-2xl p-5" aria-labelledby="editor-title">
                  <div className="flex items-start justify-between gap-3">
                    <div>
                      <h3 id="editor-title" className="font-display text-base font-bold">New revision of {selected.key}</h3>
                      <p className="mt-1 text-xs text-[var(--muted)]">Saving keeps the old revision and sends this one back for review.</p>
                    </div>
                    <button type="button" className="text-xs font-semibold text-[var(--muted)] hover:underline" onClick={() => setEditorOpen(false)}>Cancel</button>
                  </div>
                  <ContentEditor
                    key={editorSchemaVersion}
                    typeId={selected.typeId}
                    schemaVersion={editorSchemaVersion}
                    value={editorContent}
                    onChange={setEditorContent}
                  />
                  {newerSchema ? (
                    <label className="flex items-start gap-2 text-sm" htmlFor="migrate-schema">
                      <input
                        id="migrate-schema"
                        type="checkbox"
                        className="mt-1"
                        checked={migrateSchema}
                        onChange={(event) => setMigrateSchema(event.target.checked)}
                      />
                      <span>
                        Move this item onto schema v{newerSchema.version}. The new revision is checked against that schema.
                        Earlier revisions stay on v{selected.schemaVersion}. The type does not change.
                      </span>
                    </label>
                  ) : null}
                  <label className="block space-y-1 text-xs font-semibold" htmlFor="revision-reason">
                    <span>What changed and why</span>
                    <input id="revision-reason" required className="field font-normal" placeholder="e.g. Clarified the empty-title rule" value={editorReason} onChange={(e) => setEditorReason(e.target.value)} />
                  </label>
                  <button className="btn btn-primary" disabled={!live || busy || !editorReason.trim() || !editorContent.trim() || unchanged}>
                    Save revision
                  </button>
                  {unchanged ? <p className="text-xs text-[var(--muted)]">No changes yet.</p> : null}
                </form>
              ) : null}

              <section className="panel overflow-hidden rounded-2xl">
                <div className="flex gap-1 border-b border-[var(--line)] px-3 pt-2" role="tablist" aria-label="Revision views">
                  {([
                    ['read', 'Read'],
                    ['changes', baseline ? 'What changed' : 'What changed'],
                    ['questions', openQuestions > 0 ? `Questions (${questions.length}, ${openQuestions} waiting)` : `Questions (${questions.length})`],
                    ['history', `History (${reviews.length})`],
                  ] as [Tab, string][]).map(([id, label]) => (
                    <button
                      key={id}
                      type="button"
                      role="tab"
                      aria-selected={tab === id}
                      onClick={() => setTab(id)}
                      className={`-mb-px rounded-t-lg border-x border-t px-4 py-2 text-sm font-semibold ${
                        tab === id ? 'border-[var(--line)] bg-white' : 'border-transparent text-[var(--muted)] hover:text-[var(--ink)]'
                      }`}
                    >
                      {label}
                    </button>
                  ))}
                </div>
                <div className="p-5">
                  {!viewed ? (
                    <p className="text-sm text-[var(--muted)]" role={revisionsFailed ? 'alert' : undefined}>
                      {revisionsFailed
                        ? 'The revision could not be loaded, so it cannot be approved yet.'
                        : selected.currentRevisionId
                          ? 'Loading the revision…'
                          : 'This item has no content yet. Use “Edit this item” to add the first revision.'}
                    </p>
                  ) : tab === 'read' ? (
                    <ContentView
                      raw={viewed.content}
                      form={readForm}
                      changed={changes}
                      onAsk={(field) => {
                        setAskField(field);
                        setTab('questions');
                      }}
                    />
                  ) : tab === 'changes' ? (
                    baseline ? (
                      <div className="space-y-4">
                        <label className="flex flex-wrap items-center gap-2 text-xs font-semibold" htmlFor="compare-picker">
                          Compared with
                          <select id="compare-picker" className="field w-auto py-1.5 text-xs" value={baseline.id} onChange={(e) => setCompareId(e.target.value)}>
                            {[...olderRevisions].reverse().map((entry) => (
                              <option key={entry.id} value={entry.id}>
                                Revision {entry.revisionNumber}{entry.id === lastApprovedBefore?.id ? ' (last approved)' : ''}
                              </option>
                            ))}
                          </select>
                        </label>
                        <RevisionDiff changes={changes} fromLabel={`Revision ${baseline.revisionNumber}`} toLabel={`Revision ${viewed.revisionNumber}`} />
                      </div>
                    ) : (
                      <p className="text-sm text-[var(--muted)]">This is the first revision, so there is nothing earlier to compare with.</p>
                    )
                  ) : tab === 'questions' ? (
                    <KnowledgeQuestions
                      item={selected}
                      current={current}
                      questions={questions}
                      labelOf={labelOf}
                      prefillField={askField}
                      canAsk={live}
                      busy={busy}
                      onAsk={askQuestion}
                      onWithdraw={withdrawQuestion}
                      assistantEnabled={assistantEnabled}
                      onAskAssistant={answerWithAssistant}
                    />
                  ) : reviewsFailed ? (
                    <p className="text-sm text-[var(--muted)]" role="alert">The review history could not be loaded. You can still approve or reject the current revision.</p>
                  ) : reviews.length === 0 ? (
                    <p className="text-sm text-[var(--muted)]">No one has approved or rejected a revision of this item yet.</p>
                  ) : (
                    <ol className="space-y-3">
                      {[...reviews].reverse().map((entry) => (
                        <li key={`${entry.revisionId}-${entry.decidedAt}`} className="rounded-xl border border-[var(--line)] bg-white px-4 py-3">
                          <div className="flex flex-wrap items-center gap-2">
                            <StateBadge value={entry.decision} />
                            <span className="text-sm font-semibold">Revision {entry.revisionNumber}</span>
                            <span className="text-xs text-[var(--muted)]">by {labelOf(entry.reviewerId)} · {formatWhen(entry.decidedAt)}</span>
                          </div>
                          <p className="mt-2 text-sm">{entry.comment ?? <span className="italic text-[var(--muted)]">No comment</span>}</p>
                        </li>
                      ))}
                    </ol>
                  )}
                </div>
              </section>

              <section ref={decisionPanel} className="panel scroll-mt-6 rounded-2xl p-5" aria-labelledby="decision-title">
                <h3 id="decision-title" className="font-display text-base font-bold">
                  {selected.currentRevisionId ? `Your decision on revision ${current?.revisionNumber ?? selected.currentRevisionNumber}` : 'Your decision'}
                </h3>
                {decisionError ? (
                  <p className="mt-3 rounded-lg bg-rose-50 px-3 py-2 text-sm text-rose-800" role="alert">{decisionError}</p>
                ) : null}
                {!selected.currentRevisionId ? (
                  <p className="mt-2 text-sm text-[var(--muted)]">This item has no revision yet. Edit this item to write the first one, then approve that revision.</p>
                ) : !awaitingDecision ? (
                  <p className="mt-2 text-sm text-[var(--muted)]">
                    Revision {selected.currentRevisionNumber} is already {selected.state === 'Approved' ? 'approved' : selected.state === 'Rejected' ? 'rejected' : selected.state.toLowerCase()}. Edit this item to send a new revision for review.
                  </p>
                ) : revisionsFailed ? (
                  <div className="mt-2 flex flex-wrap items-center gap-3">
                    <p className="text-sm text-[var(--muted)]">The revision could not be loaded, so it cannot be approved yet.</p>
                    <button type="button" className="btn btn-ghost" onClick={() => setRevisionAttempt((attempt) => attempt + 1)}>Try again</button>
                  </div>
                ) : viewingOlder && current ? (
                  <div className="mt-2 flex flex-wrap items-center gap-3">
                    <p className="text-sm text-[var(--muted)]">You are reading an older revision. Switch to revision {current.revisionNumber} before approving it.</p>
                    <button type="button" className="btn btn-ghost" onClick={() => setViewedId(null)}>Switch to current</button>
                  </div>
                ) : project?.mayManage === false ? (
                  <p className="mt-2 text-sm text-[var(--muted)]">An Owner or Admin approves it or sends it back. You can read it, and ask the agent about it.</p>
                ) : !current ? (
                  <p className="mt-2 text-sm text-[var(--muted)]">Loading the revision…</p>
                ) : (
                  <>
                    <p className="mt-2 text-xs leading-relaxed text-[var(--muted)]">
                      Recorded with your identity, the time and your comment. If someone saves a newer revision first, your decision is refused so you never approve text you have not read.
                    </p>
                    {openQuestions > 0 ? (
                      <p className="mt-3 rounded-lg bg-amber-50 px-3 py-2 text-xs text-amber-900" role="status">
                        {openQuestions === 1 ? '1 question you asked is' : `${openQuestions} questions you asked are`} still waiting for the agent.{' '}
                        <button type="button" className="font-semibold underline" onClick={() => setTab('questions')}>See the questions</button>
                      </p>
                    ) : null}
                    <label className="mt-3 block space-y-1 text-xs font-semibold" htmlFor="review-comment">
                      <span>Comment <span className="font-normal text-[var(--muted)]">(optional to approve, required to reject)</span></span>
                      <textarea
                        id="review-comment"
                        className="field min-h-20 font-normal"
                        aria-invalid={rejectMissingReason}
                        aria-describedby={rejectMissingReason ? 'reject-hint' : undefined}
                        value={reviewComment}
                        onChange={(e) => setReviewComment(e.target.value)}
                      />
                    </label>
                    {rejectMissingReason ? <p id="reject-hint" className="mt-1 text-xs text-rose-800" role="alert">Say what needs to change so the author can fix it.</p> : null}
                    <div className="mt-3 flex flex-wrap items-center gap-2">
                      <button type="button" className="btn btn-primary" disabled={!canDecide} onClick={() => { setDecisionError(null); setConfirmApprove(true); }}>
                        Approve revision {current.revisionNumber}
                      </button>
                      <button
                        type="button"
                        className="btn btn-ghost"
                        disabled={!canDecide}
                        onClick={() => {
                          setTouchedReject(true);
                          if (reviewComment.trim()) {
                            setDecisionError(null);
                            setConfirmReject(true);
                          }
                        }}
                      >
                        Reject…
                      </button>
                      <button type="button" className="btn btn-ghost" disabled={!live} onClick={() => setTab('questions')}>
                        Ask the agent first
                      </button>
                      {nextToReview ? (
                        <button type="button" className="ml-auto text-sm font-semibold text-[var(--signal)] hover:underline" onClick={() => select(nextToReview.id)}>
                          Next to review: {nextToReview.key} →
                        </button>
                      ) : null}
                    </div>
                  </>
                )}
              </section>

              <div>
                <KnowledgeContext item={selected} />
                <AgentBundle key={selected.id} knowledgeItemId={selected.id} />
              </div>
            </>
          )}
        </div>
      </div>

      <ConfirmDialog
        open={confirmApprove}
        title="Approve this revision?"
        body={(
          <div className="space-y-3">
            <p>You are approving revision {selected?.currentRevisionNumber ?? ''} of “{selected?.title ?? ''}”. This is recorded with your identity and comment. It does not verify evidence and does not carry over to later revisions.</p>
            {decisionError ? <p role="alert" className="rounded-lg bg-rose-50 px-3 py-2 text-rose-800">{decisionError}</p> : null}
          </div>
        )}
        confirmLabel="Approve"
        busy={busy}
        onCancel={() => setConfirmApprove(false)}
        onConfirm={() => decide('approve')}
      />
      <ConfirmDialog
        open={confirmReject}
        title="Reject this revision?"
        body={(
          <div className="space-y-3">
            <p>The rejection and your reason are recorded. The author must save a new revision to continue.</p>
            {decisionError ? <p role="alert" className="rounded-lg bg-rose-50 px-3 py-2 text-rose-800">{decisionError}</p> : null}
          </div>
        )}
        confirmLabel="Reject"
        danger
        busy={busy}
        onCancel={() => setConfirmReject(false)}
        onConfirm={() => decide('reject')}
      />
    </div>
  );
}
