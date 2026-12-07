import { useEffect, useRef } from 'react';
import { useLocation } from 'react-router-dom';
import { useAuth } from '../auth/AuthContext';
import { apiFetch } from '../lib/api';
import { useWorkspace } from '../workspace/WorkspaceContext';
import { Panel } from './Panel';

/** Whether finished work needs two people, or whether one may check and approve it. An Owner decides. */
export function ApprovalSettingsPanel() {
  const { tenantId, project, live, busy, run, members, refreshProjects } = useWorkspace();
  const { principalId } = useAuth();
  const { hash } = useLocation();
  const panel = useRef<HTMLDivElement>(null);
  const alone = members.length > 0 && !members.some((member) => member.status === 'Active' && ['Owner', 'Admin'].includes(member.role) && member.principalId !== principalId);

  useEffect(() => {
    if (hash === '#approval') panel.current?.scrollIntoView?.({ block: 'center' });
  }, [hash]);

  async function choose(allowed: boolean) {
    if (!tenantId || !project || allowed === (project.soloApproval === true)) return;
    const saved = await run(() =>
      apiFetch(`/tenants/${tenantId}/projects/${project.id}/solo-approval`, { method: 'PUT', body: JSON.stringify({ allowed }) }),
    );
    if (saved !== undefined) await refreshProjects();
  }

  const choice = (allowed: boolean, title: string, text: string) => (
    <label className="flex cursor-pointer items-start gap-3 rounded-xl border border-[var(--line)] bg-white px-4 py-3">
      <input
        type="radio"
        name="solo-approval"
        className="mt-1"
        checked={(project?.soloApproval === true) === allowed}
        disabled={!live || busy || !project}
        onChange={() => void choose(allowed)}
      />
      <span>
        <span className="block text-sm font-semibold">{title}</span>
        <span className="block text-sm leading-relaxed text-[var(--muted)]">{text}</span>
      </span>
    </label>
  );

  return (
    <div ref={panel} id="approval">
      <Panel title="Who may approve finished work" subtitle={`For the project ${project?.name ?? ''}. An Owner decides, and every change is recorded.`}>
        <fieldset className="space-y-3 px-5 py-5">
          <legend className="sr-only">Who may approve finished work</legend>
          {choice(false, 'Two people', 'One person checks the work and another approves it. Best wherever two people can look.')}
          {choice(true, 'One person may do both', 'Whoever checks the work may approve it as well. The history still says who did what. Whoever built it can do neither.')}
          {alone && project?.soloApproval !== true ? (
            <p className="rounded-lg bg-amber-50 px-3 py-2 text-sm text-amber-900">
              Nobody else in this workspace can approve work yet, so nothing can be finished. Add another Owner or Admin, or let one person do both.
            </p>
          ) : null}
        </fieldset>
      </Panel>
    </div>
  );
}
