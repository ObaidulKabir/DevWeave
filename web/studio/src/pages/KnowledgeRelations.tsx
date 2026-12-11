import { useMemo, useState } from 'react';
import { Link } from 'react-router-dom';
import { EmptyState, Panel } from '../components/Panel';
import { StateBadge } from '../components/StateBadge';
import { MetaLine } from '../components/MetaLine';
import { RelationGuide } from '../components/RelationGuide';
import { RelationProposalsPanel } from '../components/RelationProposalsPanel';
import { relationWords, useRelationPhrases, useRelationTypes } from '../lib/catalogue';
import { channelMessageCount } from '../lib/coordination';
import { shortId } from '../lib/format';
import { describeDetails } from '../lib/relations';
import { useWorkspace } from '../workspace/WorkspaceContext';

/** The relation list that used to be its own page, shown with the knowledge it connects. */
export function KnowledgeRelations() {
  const { relationships, knowledge, channels } = useWorkspace();
  const postedMessages = useMemo(() => channelMessageCount(channels), [channels]);
  const phrases = useRelationPhrases();
  const types = useRelationTypes();
  const [showRemoved, setShowRemoved] = useState(false);
  const titleFor = (id: string) => (
    <Link className="text-sm font-semibold hover:underline" to={`/knowledge?item=${id}`}>
      {knowledge.find((item) => item.id === id)?.title ?? shortId(id)}
    </Link>
  );
  const removed = relationships.filter((rel) => rel.status !== 'Active').length;
  const shown = showRemoved ? relationships : relationships.filter((rel) => rel.status === 'Active');

  return (
    <div id="relations" className="scroll-mt-6 space-y-6">
      <RelationProposalsPanel />
      <p className="text-sm leading-relaxed text-[var(--muted)]">
        Click one knowledge item on the board, then the other, then the sentence that is true. A component satisfies a
        requirement, a test case verifies it, and a screen serves a persona. Work-item dependencies stay separate.
      </p>
      <Panel title="Which relation to use" subtitle="What each one means and what it may connect. Anything else is refused.">
        <RelationGuide />
      </Panel>
      <Panel
        title="Relationship explorer"
        subtitle="Read each row from source to target."
        actions={
          removed > 0 ? (
            <button type="button" className="btn btn-ghost text-xs" aria-pressed={showRemoved} onClick={() => setShowRemoved(!showRemoved)}>
              {showRemoved ? 'Hide' : 'Show'} {removed} no longer in use
            </button>
          ) : undefined
        }
      >
        {shown.length === 0 ? (
          <EmptyState
            label={
              postedMessages > 0
                ? 'No published relations yet. Agent Relations messages are on Coordination until Plan review is approved.'
                : 'Nothing is connected yet. Use the board above: click one knowledge item, then the other, then the sentence that is true.'
            }
          />
        ) : (
          <div className="divide-y divide-[var(--line)]">
            {shown.map((rel) => {
              const details = describeDetails(rel.relationTypeCode, rel.details, types);
              return (
                <div key={rel.id} className="px-5 py-4">
                  <div className="flex flex-wrap items-center justify-between gap-2">
                    <span className="text-xs font-semibold uppercase tracking-wide text-[var(--signal)]">Knowledge relationship</span>
                    <StateBadge value={rel.status} />
                  </div>
                  <div className="mt-3 grid gap-2 sm:grid-cols-[1fr_auto_1fr] sm:items-center">
                    <div className="rounded-lg bg-[var(--paper)] px-3 py-2">
                      <p className="text-[11px] text-[var(--muted)]">Source</p>
                      {titleFor(rel.sourceItemId)}
                    </div>
                    <div className="text-center text-xs font-semibold text-[var(--signal)]" title={rel.relationTypeCode}>
                      <span>{phrases.get(rel.relationTypeCode)?.phrase ?? relationWords(rel.relationTypeCode)}</span>
                      <span aria-hidden="true"> →</span>
                    </div>
                    <div className="rounded-lg bg-[var(--paper)] px-3 py-2">
                      <p className="text-[11px] text-[var(--muted)]">Target</p>
                      {titleFor(rel.targetItemId)}
                    </div>
                  </div>
                  {details ? <p className="mt-2 text-xs text-[var(--ink-soft)]">{details}</p> : null}
                  {rel.rationale ? <p className="mt-1 text-xs text-[var(--muted)]">Because: {rel.rationale}</p> : null}
                  <MetaLine source={rel.createdBy} updatedAt={rel.createdAt} />
                </div>
              );
            })}
          </div>
        )}
      </Panel>
    </div>
  );
}
