import { Link } from 'react-router-dom';
import { formatWhen } from '../../lib/format';
import { gitHubCommit } from '../../lib/sourceControl';
import type { Campaign } from '../../lib/types';
import { Panel } from '../Panel';
import { StateBadge } from '../StateBadge';
import { CommitLink } from './CommitLink';

/** The commit each campaign started from. It is fixed when the campaign is created, so there is nothing to change here. */
export function PinsSection({ campaigns }: { campaigns: Campaign[] | null }) {
  return (
    <Panel title="Where campaigns started" subtitle="The commit each campaign started from. It never changes, so every agent in a campaign builds on the same code.">
      {campaigns === null ? (
        <p className="px-5 py-5 text-sm text-[var(--danger)]" role="alert">The campaigns could not be read. Reload the page to try again.</p>
      ) : campaigns.length === 0 ? (
        <p className="px-5 py-8 text-sm text-[var(--muted)]">
          No campaign yet. <Link className="font-semibold text-[var(--signal)] hover:underline" to="/coordination">Start one on Coordination</Link>, and its commit shows up here.
        </p>
      ) : (
        <ul className="divide-y divide-[var(--line)]">
          {campaigns.map((campaign) => (
            <li key={campaign.id} className="px-5 py-4 text-sm" aria-label={campaign.objective}>
              <div className="flex flex-wrap items-start justify-between gap-2">
                <p className="min-w-0 break-words font-semibold">{campaign.objective}</p>
                <StateBadge value={campaign.status} />
              </div>
              {(campaign.pins ?? []).map((pin) => (
                <p key={pin.codebaseTargetId} className="mt-1 break-words">
                  {pin.repositoryId}, {pin.targetBranch} at <CommitLink sha={pin.baseCommitSha} href={gitHubCommit(pin.provider, pin.repositoryId, pin.baseCommitSha)} />
                </p>
              ))}
              {(campaign.pins ?? []).length === 0 ? <p className="mt-1 text-[var(--muted)]">No pinned commit.</p> : null}
              <p className="mt-1 text-xs text-[var(--muted)]">Created {formatWhen(campaign.createdAt)}</p>
            </li>
          ))}
        </ul>
      )}
    </Panel>
  );
}
