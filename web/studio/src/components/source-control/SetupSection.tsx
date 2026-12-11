import { ReactNode } from 'react';
import { Link } from 'react-router-dom';
import type { CodebaseTarget, ConnectedRepository, WorkItem } from '../../lib/types';
import { whenWords } from '../../lib/workStatus';
import { Panel } from '../Panel';

/** What has to be in place, and what already is. Each step is done elsewhere on the page, or at GitHub. */
export function SetupSection({ pointers, connections, workItems }: {
  /** Null when they could not be read. */
  pointers: CodebaseTarget[] | null;
  /** Null while they are not known. */
  connections: ConnectedRepository[] | null;
  workItems: WorkItem[];
}) {
  const hasRepository = (pointers ?? []).some((pointer) => (pointer.state ?? 'Accepted') === 'Accepted');
  const connected = connections ?? [];
  const heard = connected.filter((entry) => entry.lastHeardAt);
  const link = (hash: string, text: string) => <Link className="font-semibold text-[var(--signal)] hover:underline" to={`/source-control#${hash}`}>{text}</Link>;
  const steps: { done: boolean; title: string; text: ReactNode }[] = [
    {
      done: hasRepository, title: 'Say where the code is',
      text: hasRepository ? 'Campaigns can start from this project’s repositories.' : <>An agent adds its repository when it connects, or you {link('repositories', 'add it by hand')}.</>,
    },
    {
      done: connected.length > 0, title: 'Connect GitHub',
      text: connected.length > 0 ? `Connected: ${connected.map((entry) => entry.repository).join(', ')}.` : <>{link('github', 'Connect the repository')}, then paste the address and the secret into a new webhook at GitHub.</>,
    },
    {
      done: heard.length > 0, title: 'Hear from GitHub',
      text: heard.length > 0 ? heard.map((entry) => `${entry.repository} last wrote ${whenWords(entry.lastHeardAt)}.`).join(' ')
        : connected.length > 0 ? 'GitHub has not written yet. Open the webhook at GitHub and look at Recent Deliveries: DevWeave answers each message with a sentence.'
          : 'GitHub writes as soon as the webhook is there.',
    },
    {
      done: workItems.some((item) => (item.pullRequests ?? []).length > 0), title: 'See the first pull request',
      text: 'A pull request shows up when its branch name contains the key of the work, for example feature/W-12-checkout. Agents are told so when they take work.',
    },
  ];
  // Once everything is there it only takes room.
  if (steps.every((step) => step.done)) return <p className="panel rounded-2xl px-5 py-4 text-sm"><span className="font-semibold text-emerald-800">Set up is done.</span> GitHub tells DevWeave about your pull requests.</p>;
  return (
    <Panel title="Set up" subtitle="What it takes to see GitHub’s side of the work here.">
      <ol className="divide-y divide-[var(--line)]">
        {steps.map((step) => (
          <li key={step.title} className="flex gap-3 px-5 py-4 text-sm">
            <span className={`mt-0.5 flex h-5 w-5 shrink-0 items-center justify-center rounded-full text-xs font-bold ${step.done ? 'bg-emerald-100 text-emerald-900' : 'border border-[var(--line)] bg-white'}`} aria-hidden="true">{step.done ? '✓' : ''}</span>
            <div className="min-w-0">
              <p className="font-semibold">{step.title}<span className="sr-only">{step.done ? ', done' : ', not done yet'}</span></p>
              <p className="mt-0.5 break-words leading-relaxed text-[var(--muted)]">{step.text}</p>
            </div>
          </li>
        ))}
      </ol>
    </Panel>
  );
}
