import { useEffect, useState } from 'react';
import { apiFetch } from '../lib/api';
import { formatWhen } from '../lib/format';
import { useWorkspace } from '../workspace/WorkspaceContext';
import { studioCommit } from './VersionTag';

type ApiVersion = { service: string; version: string; commit?: string | null; startedAt?: string | null };

/**
 * Which DevWeave build this Studio and the API are, so an owner can check what is deployed before re-testing
 * something that was reported as fixed. Both come from one build, so a different API version means the page is
 * older or newer than the server. The API part needs a signed-in session.
 */
export function BuildInfo() {
  const { live } = useWorkspace();
  const [api, setApi] = useState<ApiVersion | 'unavailable' | null>(null);

  useEffect(() => {
    if (!live) {
      setApi(null);
      return;
    }
    let cancelled = false;
    apiFetch<ApiVersion>('/version')
      .then((value) => {
        if (!cancelled) setApi(value);
      })
      .catch(() => {
        if (!cancelled) setApi('unavailable');
      });
    return () => {
      cancelled = true;
    };
  }, [live]);

  const commit = studioCommit() ?? 'no commit recorded';
  const apiKnown = typeof api === 'object' && api !== null;
  const mismatch = apiKnown && api.version !== __DEVWEAVE_VERSION__;

  return (
    <div
      className="rounded-xl border border-[var(--line)] bg-white p-3 text-[10px] leading-relaxed text-[var(--muted)]"
      aria-label="Build information"
    >
      <p className="font-semibold text-[var(--ink-soft)]">DevWeave {__DEVWEAVE_VERSION__}</p>
      <p className="mt-1 font-mono" title={`Built ${__DEVWEAVE_BUILT_AT__}`}>
        Studio · {commit}
      </p>
      <p
        className="break-all font-mono"
        title={
          apiKnown ? `${api.commit ?? 'no commit recorded'}${api.startedAt ? ` · started ${formatWhen(api.startedAt)}` : ''}` : undefined
        }
      >
        {api === null
          ? 'API · sign in to check'
          : api === 'unavailable'
            ? 'API · version unavailable'
            : `API ${api.version} · ${api.commit ? api.commit.slice(0, 7) : 'no commit recorded'}`}
      </p>
      {mismatch ? (
        <p className="mt-1 text-amber-800" role="status">
          This page and the API are different builds. Reload the page; if it stays, the deploy did not finish.
        </p>
      ) : null}
    </div>
  );
}
