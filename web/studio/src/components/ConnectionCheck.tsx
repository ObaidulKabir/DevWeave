import { useEffect, useState } from 'react';
import { apiFetch } from '../lib/api';
import type { KeyTestResult } from '../lib/types';

/** The stages of a key test or connection check, one line each, with what to fix when one fails. */
export function StageList({ result }: { result: KeyTestResult }) {
  return (
    <div className="rounded-lg border border-[var(--line)] bg-white px-3 py-2" role="status">
      <p className="text-xs font-semibold text-[var(--ink)]">
        {result.ok ? 'Ready: nothing is blocking this agent.' : 'Not ready: something is blocking this agent.'}
      </p>
      <ul className="mt-1 space-y-1 text-xs">
        {result.stages.map((stage) => (
          <li key={stage.name}>
            <span className="font-mono">
              {stage.status === 'passed' ? '✓' : stage.status === 'failed' ? '✗' : '–'} {stage.name}
            </span>{' '}
            <span className="text-[var(--muted)]">{stage.detail}</span>
          </li>
        ))}
      </ul>
    </div>
  );
}

/**
 * Checks that an agent is set up to reach the current project over MCP, without needing a key secret:
 * the agent is active, has a usable key, belongs to the project, holds an approved grant, and MCP answers.
 * It works for keys issued long ago, which "Test this key" cannot check because the secret is gone.
 */
export function ConnectionCheck({
  tenantId,
  agentId,
  projectId,
  projectName,
  live,
}: {
  tenantId?: string;
  agentId?: string;
  projectId?: string;
  projectName?: string;
  live: boolean;
}) {
  const [checking, setChecking] = useState(false);
  const [result, setResult] = useState<KeyTestResult | null>(null);
  const [error, setError] = useState<string | null>(null);

  // A result belongs to one agent and one project; do not carry it over when either changes.
  useEffect(() => {
    setResult(null);
    setError(null);
  }, [agentId, projectId]);

  const blocked = !live
    ? 'Connect a live project to check the connection.'
    : !agentId
      ? 'Select an agent to check.'
      : !projectId
        ? 'Select a project to check the connection.'
        : null;

  async function run() {
    if (blocked || !tenantId || !agentId || !projectId) return;
    setChecking(true);
    setError(null);
    try {
      setResult(
        await apiFetch<KeyTestResult>(`/tenants/${tenantId}/agents/${agentId}/connection-check`, {
          method: 'POST',
          body: JSON.stringify({ projectId }),
        }),
      );
    } catch (err) {
      setResult(null);
      setError(err instanceof Error ? err.message : 'The connection check failed.');
    } finally {
      setChecking(false);
    }
  }

  return (
    <div className="space-y-2">
      <div className="flex flex-wrap items-center gap-3">
        <button
          type="button"
          className="btn btn-ghost"
          disabled={blocked !== null || checking}
          aria-describedby="connection-check-help"
          onClick={() => void run()}
        >
          {checking ? 'Checking…' : 'Check connection'}
        </button>
        <p id="connection-check-help" className="min-w-0 flex-1 text-xs text-[var(--muted)]">
          {blocked ??
            `Checks this agent's keys, membership and grants${projectName ? ` on ${projectName}` : ''} without needing a secret.`}
        </p>
      </div>
      {error ? (
        <p role="alert" className="text-xs text-rose-800">
          {error}
        </p>
      ) : null}
      {result ? <StageList result={result} /> : null}
    </div>
  );
}
