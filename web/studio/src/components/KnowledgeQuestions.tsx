import { FormEvent, useEffect, useState } from 'react';
import { humanizeKey, parseContent } from '../lib/content';
import { formatWhen } from '../lib/format';
import type { KnowledgeItem, KnowledgeQuestion, KnowledgeRevision } from '../lib/types';
import { StateBadge } from './StateBadge';

const STARTERS = [
  'Why was this chosen over the alternatives?',
  'What is deliberately left out of this?',
  'How will we know this is done and working?',
  'What does this depend on, and what depends on it?',
];

const STATUS_LABEL: Record<string, string> = {
  Open: 'Waiting for the agent',
  Answered: 'Answered',
  Withdrawn: 'Withdrawn',
};

/**
 * Ask the agent that designed an item, in plain words, and read its answer next to the item before you decide.
 * An answer is text only: it never changes the item or approves anything.
 */
export function KnowledgeQuestions({
  item,
  current,
  questions,
  labelOf,
  prefillField,
  canAsk,
  busy,
  onAsk,
  onWithdraw,
  assistantEnabled = false,
  onAskAssistant,
}: {
  item: KnowledgeItem;
  current: KnowledgeRevision | null;
  questions: KnowledgeQuestion[];
  labelOf: (id?: string | null) => string;
  prefillField: string;
  canAsk: boolean;
  busy: boolean;
  onAsk: (field: string, text: string) => Promise<boolean>;
  onWithdraw: (question: KnowledgeQuestion) => void;
  /** The DevWeave assistant is on for this workspace, so a waiting question can be answered now. */
  assistantEnabled?: boolean;
  onAskAssistant?: (question: KnowledgeQuestion) => void;
}) {
  const [field, setField] = useState(prefillField);
  const [text, setText] = useState('');
  const [touched, setTouched] = useState(false);

  useEffect(() => setField(prefillField), [prefillField]);

  const parsed = current ? parseContent(current.content) : null;
  const fields = parsed?.ok && typeof parsed.value === 'object' && parsed.value !== null && !Array.isArray(parsed.value)
    ? Object.keys(parsed.value as Record<string, unknown>)
    : [];
  const missing = touched && !text.trim();
  const open = questions.filter((q) => q.status === 'Open').length;

  async function submit(event: FormEvent) {
    event.preventDefault();
    setTouched(true);
    if (!text.trim()) return;
    if (await onAsk(field, text.trim())) {
      setText('');
      setTouched(false);
    }
  }

  const composer = (
      <form onSubmit={submit} className="space-y-3" aria-label="Ask the designing agent">
        <div>
          <h4 className="text-sm font-semibold">Ask the agent that designed this</h4>
          <p className="mt-1 text-xs leading-relaxed text-[var(--muted)]">
            The agent reads your question the next time it checks in and answers here, in text. Its answer never changes
            the item or approves it, so you still decide. Ask before you approve if anything is unclear.
            {assistantEnabled ? ' Not willing to wait? Once asked, the DevWeave assistant can answer it straight away.' : ''}
          </p>
        </div>

        <div className="flex flex-wrap gap-1.5" aria-label="Suggested questions">
          {STARTERS.map((starter) => (
            <button
              key={starter}
              type="button"
              className="rounded-full border border-[var(--line)] bg-white px-3 py-1 text-xs hover:bg-slate-50"
              onClick={() => setText(starter)}
            >
              {starter}
            </button>
          ))}
        </div>

        {fields.length > 0 ? (
          <label className="block space-y-1 text-xs font-semibold" htmlFor="question-field">
            <span>About</span>
            <select id="question-field" className="field w-auto" value={field} onChange={(e) => setField(e.target.value)}>
              <option value="">The whole item</option>
              {fields.map((key) => <option key={key} value={key}>{humanizeKey(key)}</option>)}
            </select>
          </label>
        ) : null}

        <label className="block space-y-1 text-xs font-semibold" htmlFor="question-text">
          <span>Your question</span>
          <textarea
            id="question-text"
            className="field min-h-24 font-normal"
            maxLength={2000}
            aria-invalid={missing}
            aria-describedby={missing ? 'question-hint' : undefined}
            value={text}
            onChange={(e) => setText(e.target.value)}
            placeholder="What would you like the agent to explain or reconsider?"
          />
        </label>
        {missing ? <p id="question-hint" className="text-xs text-rose-800" role="alert">Write the question first.</p> : null}
        <div className="flex flex-wrap items-center gap-3">
          <button className="btn btn-primary" disabled={!canAsk || busy || !current}>Ask the agent</button>
          {!current ? <span className="text-xs text-[var(--muted)]">There is no revision to ask about yet.</span> : null}
          {!canAsk && current ? <span className="text-xs text-[var(--muted)]">You need a live connection and editor access to ask.</span> : null}
        </div>
      </form>
  );

  const thread = (
      <div>
        <h4 className="text-sm font-semibold">
          Questions about {item.key}{questions.length > 0 ? ` (${questions.length}${open > 0 ? `, ${open} waiting` : ''})` : ''}
        </h4>
        {questions.length === 0 ? (
          <p className="mt-2 text-sm text-[var(--muted)]">Nobody has asked anything about this item yet.</p>
        ) : (
          <ol className="mt-3 space-y-3">
            {[...questions].reverse().map((q) => {
              const older = q.revisionId !== item.currentRevisionId;
              return (
                <li key={q.id} className="rounded-xl border border-[var(--line)] bg-white px-4 py-3">
                  <div className="flex flex-wrap items-center gap-2 text-xs text-[var(--muted)]">
                    <StateBadge value={q.status} />
                    <span>{STATUS_LABEL[q.status] ?? q.status}</span>
                    <span>· asked by {labelOf(q.askedBy)} · {formatWhen(q.askedAt)}</span>
                    {q.field ? <span className="rounded bg-slate-100 px-1.5 py-0.5 font-semibold text-slate-700">{humanizeKey(q.field)}</span> : null}
                    {older ? <span className="rounded bg-amber-100 px-1.5 py-0.5 font-semibold text-amber-900">about an earlier revision</span> : null}
                  </div>
                  <p className="mt-2 whitespace-pre-wrap text-sm font-semibold">{q.text}</p>
                  {q.status === 'Answered' ? (
                    <div className="mt-3 rounded-lg border-l-4 border-teal-500 bg-teal-50/60 px-3 py-2">
                      <p className="text-xs text-teal-900">
                        {labelOf(q.answeredBy)} answered · {formatWhen(q.answeredAt)}
                      </p>
                      <p className="mt-1 whitespace-pre-wrap text-sm leading-relaxed">{q.answer}</p>
                    </div>
                  ) : null}
                  {q.status === 'Open' ? (
                    <div className="mt-2 flex flex-wrap items-center gap-3">
                      <p className="text-xs text-[var(--muted)]">No answer yet. You can still decide, but the agent has not responded.</p>
                      {assistantEnabled && onAskAssistant && canAsk ? (
                        <button
                          type="button"
                          className="btn btn-primary px-3 py-1 text-xs"
                          disabled={busy}
                          onClick={() => onAskAssistant(q)}
                          title="The DevWeave assistant reads the revision you asked about and answers now. It is billed like any assistant call."
                        >
                          {busy ? 'Answering…' : 'Answer now with the DevWeave assistant'}
                        </button>
                      ) : null}
                      <button type="button" className="text-xs font-semibold text-[var(--signal)] hover:underline" disabled={busy} onClick={() => onWithdraw(q)}>
                        Withdraw
                      </button>
                    </div>
                  ) : null}
                </li>
              );
            })}
          </ol>
        )}
      </div>
  );

  // Once there are questions, reading the answers matters more than writing another, so they come first.
  return (
    <div className="space-y-5">
      {questions.length > 0 ? <>{thread}{composer}</> : <>{composer}{thread}</>}
    </div>
  );
}
