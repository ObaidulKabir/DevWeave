import { FormEvent, useCallback, useEffect, useState } from 'react';
import { ApiError, apiFetch } from '../lib/api';
import { formatWhen } from '../lib/format';
import { useWorkspace } from '../workspace/WorkspaceContext';
import { Panel } from './Panel';

interface AssistantSettings {
  enabled: boolean;
  name: string;
  provider: string;
  model: string;
  secondaryProvider?: string | null;
  secondaryModel?: string | null;
  maxClassification: 'Public' | 'Internal' | 'Confidential';
  monthlyBudgetUsd: number | null;
  effectiveMonthlyBudgetUsd: number;
  defaultMonthlyBudgetUsd: number;
  dailyLimitPerPersonUsd: number | null;
  atLimit: 'Warn' | 'Stop';
  requireSecondApprover: boolean;
  marginRate: number;
  billedThisMonthUsd: number;
  canManage: boolean;
  updatedAt?: string | null;
}

interface UsageLine {
  key: string;
  calls: number;
  tokens: number;
  providerCostUsd: number;
  billedUsd: number;
}

interface UsageSummary {
  calls: number;
  providerCostUsd: number;
  billedUsd: number;
  budgetUsd: number;
  byPurpose: UsageLine[];
}

interface TestResult {
  reply: string;
  provider: string;
  model: string;
  outcome: string;
  inputTokens: number;
  outputTokens: number;
  providerCostUsd: number;
  billedUsd: number;
  warning?: string | null;
  failedOverFrom?: string | null;
}

/** Small amounts keep four decimals so a fraction of a cent doesn't read as $0.00. */
function usd(value: number): string {
  return new Intl.NumberFormat(undefined, {
    style: 'currency',
    currency: 'USD',
    minimumFractionDigits: 2,
    maximumFractionDigits: value !== 0 && Math.abs(value) < 1 ? 4 : 2,
  }).format(value);
}

async function errorText(error: unknown): Promise<string> {
  if (error instanceof ApiError) {
    const body = error.body as { error?: string } | string | undefined;
    if (body && typeof body === 'object' && body.error) return body.error;
    if (typeof body === 'string' && body) {
      try {
        const parsed = JSON.parse(body) as { error?: string };
        if (parsed.error) return parsed.error;
      } catch {
        return body;
      }
    }
    return error.message;
  }
  return error instanceof Error ? error.message : 'Something went wrong.';
}

/**
 * Workspace settings for the DevWeave assistant. Everyone sees whether it is on and how much of the month's budget is
 * used; Owners and Admins change the settings, run a connection test and see the cost behind the bill.
 */
export function AssistantSettingsPanel() {
  const { tenantId, live } = useWorkspace();
  const [settings, setSettings] = useState<AssistantSettings | null>(null);
  const [usage, setUsage] = useState<UsageSummary | null>(null);
  const [form, setForm] = useState({
    enabled: false,
    maxClassification: 'Internal',
    monthlyBudget: '',
    dailyLimit: '',
    atLimit: 'Stop',
    requireSecondApprover: true,
  });
  const [saving, setSaving] = useState(false);
  const [testing, setTesting] = useState(false);
  const [notice, setNotice] = useState<string | null>(null);
  const [problem, setProblem] = useState<string | null>(null);
  const [test, setTest] = useState<TestResult | null>(null);
  const [testError, setTestError] = useState<string | null>(null);

  const base = tenantId ? `/tenants/${tenantId}/assistant` : null;

  const load = useCallback(async () => {
    if (!live || !base) return;
    try {
      const loaded = await apiFetch<AssistantSettings>(`${base}/settings`);
      setSettings(loaded);
      setForm({
        enabled: loaded.enabled,
        maxClassification: loaded.maxClassification,
        monthlyBudget: loaded.monthlyBudgetUsd == null ? '' : String(loaded.monthlyBudgetUsd),
        dailyLimit: loaded.dailyLimitPerPersonUsd == null ? '' : String(loaded.dailyLimitPerPersonUsd),
        atLimit: loaded.atLimit,
        requireSecondApprover: loaded.requireSecondApprover,
      });
      if (loaded.canManage) {
        setUsage(await apiFetch<UsageSummary>(`${base}/usage`).catch(() => null));
      }
    } catch (error) {
      setProblem(await errorText(error));
    }
  }, [live, base]);

  useEffect(() => {
    void load();
  }, [load]);

  const budgetError = form.monthlyBudget.trim() !== '' && !(Number(form.monthlyBudget) >= 0)
    ? 'Enter a budget of $0 or more, or leave it empty for the default.'
    : null;
  const dailyError = form.dailyLimit.trim() !== '' && !(Number(form.dailyLimit) > 0)
    ? 'Enter a daily limit above $0, or leave it empty for none.'
    : null;

  async function save(event: FormEvent) {
    event.preventDefault();
    if (!base || budgetError || dailyError) return;
    setSaving(true);
    setNotice(null);
    setProblem(null);
    try {
      const updated = await apiFetch<AssistantSettings>(`${base}/settings`, {
        method: 'PUT',
        body: JSON.stringify({
          enabled: form.enabled,
          maxClassification: form.maxClassification,
          monthlyBudgetUsd: form.monthlyBudget.trim() === '' ? null : Number(form.monthlyBudget),
          dailyLimitPerPersonUsd: form.dailyLimit.trim() === '' ? null : Number(form.dailyLimit),
          atLimit: form.atLimit,
          requireSecondApprover: form.requireSecondApprover,
        }),
      });
      setSettings(updated);
      setNotice(updated.enabled ? 'Saved. The DevWeave assistant is on for this workspace.' : 'Saved. The DevWeave assistant is off.');
    } catch (error) {
      setProblem(await errorText(error));
    } finally {
      setSaving(false);
    }
  }

  async function runTest() {
    if (!base) return;
    setTesting(true);
    setTest(null);
    setTestError(null);
    try {
      setTest(await apiFetch<TestResult>(`${base}/test`, { method: 'POST' }));
      await load();
    } catch (error) {
      setTestError(await errorText(error));
    } finally {
      setTesting(false);
    }
  }

  if (!live) return null;

  const spent = settings?.billedThisMonthUsd ?? 0;
  const budget = settings?.effectiveMonthlyBudgetUsd ?? 0;
  const share = budget > 0 ? Math.min(100, Math.round((spent / budget) * 100)) : 100;
  const margin = settings ? Math.round(settings.marginRate * 100) : 10;

  return (
    <Panel
      title="DevWeave assistant"
      subtitle="Answers questions about your project's design in seconds, checks drafts and suggests fixes. It never approves or changes anything on its own."
    >
      <div className="space-y-5 px-5 py-5">
        {problem ? <p role="alert" className="rounded-lg bg-rose-50 px-3 py-2 text-sm text-rose-800">{problem}</p> : null}
        {!settings ? (
          <p className="text-sm text-[var(--muted)]">Loading the assistant settings…</p>
        ) : (
          <>
            <div className="flex flex-wrap items-center gap-3">
              <span className={`rounded-full px-3 py-1 text-xs font-semibold ${settings.enabled ? 'bg-emerald-50 text-emerald-800' : 'bg-slate-100 text-slate-700'}`}>
                {settings.enabled ? 'On for this workspace' : 'Off for this workspace'}
              </span>
              <span className="text-xs text-[var(--muted)]">
                Model {settings.model}
                {settings.secondaryModel ? (
                  <> · fallback {settings.secondaryModel} (used automatically if {settings.provider} refuses a call)</>
                ) : null}
              </span>
              {settings.updatedAt ? <span className="text-xs text-[var(--muted)]">Changed {formatWhen(settings.updatedAt)}</span> : null}
            </div>

            <section aria-labelledby="assistant-spend">
              <h4 id="assistant-spend" className="text-xs font-semibold uppercase tracking-wide text-[var(--muted)]">This month</h4>
              <p className="mt-1 text-sm">
                {usd(spent)} of {usd(budget)} budget used
                {settings.monthlyBudgetUsd == null ? <span className="text-[var(--muted)]"> (default cap)</span> : null}
              </p>
              <div className="mt-2 h-2 w-full max-w-md rounded-full bg-slate-100" role="progressbar" aria-valuemin={0} aria-valuemax={100} aria-valuenow={share} aria-label="Share of the monthly budget used">
                <div className={`h-2 rounded-full ${share >= 100 ? 'bg-rose-500' : share >= 80 ? 'bg-amber-500' : 'bg-teal-600'}`} style={{ width: `${share}%` }} />
              </div>
              {usage ? (
                <p className="mt-2 text-xs text-[var(--muted)]">
                  {usage.calls} {usage.calls === 1 ? 'call' : 'calls'} · provider cost {usd(usage.providerCostUsd)} · billed {usd(usage.billedUsd)} (cost plus {margin}%)
                  {usage.byPurpose.length > 0 ? ` · ${usage.byPurpose.map((line) => `${line.key} ${usd(line.billedUsd)}`).join(', ')}` : ''}
                </p>
              ) : null}
            </section>

            {!settings.canManage ? (
              <p className="text-sm text-[var(--muted)]">
                {settings.enabled
                  ? 'Everyone with access to a project can use it.'
                  : 'An Owner or Admin can turn it on here.'}
              </p>
            ) : (
              <form onSubmit={save} className="space-y-4" aria-label="DevWeave assistant settings">
                <label className="flex items-start gap-3 text-sm">
                  <input
                    type="checkbox"
                    className="mt-1"
                    checked={form.enabled}
                    onChange={(e) => setForm({ ...form, enabled: e.target.checked })}
                  />
                  <span>
                    <span className="font-semibold">Turn on the DevWeave assistant</span>
                    <span className="mt-1 block text-xs leading-relaxed text-[var(--muted)]">
                      Project content you ask about is sent to Anthropic's Claude model to produce answers. It is excluded
                      from model training. Use is billed to this workspace at the provider's cost plus {margin}%.
                    </span>
                  </span>
                </label>

                <div className="grid gap-4 sm:grid-cols-2">
                  <div className="text-xs">
                    <p className="font-semibold">Who can use it</p>
                    <p className="mt-1 text-[var(--muted)]">Everyone with access to a project.</p>
                  </div>
                  <label className="block space-y-1 text-xs font-semibold" htmlFor="assistant-classification">
                    <span>Highest classification it may see</span>
                    <select
                      id="assistant-classification"
                      className="field"
                      value={form.maxClassification}
                      onChange={(e) => setForm({ ...form, maxClassification: e.target.value })}
                    >
                      <option value="Public">Public</option>
                      <option value="Internal">Internal (recommended)</option>
                      <option value="Confidential">Confidential</option>
                    </select>
                    <span className="block font-normal text-[var(--muted)]">Restricted content is never shared.</span>
                  </label>
                  <label className="block space-y-1 text-xs font-semibold" htmlFor="assistant-budget">
                    <span>Monthly budget (USD)</span>
                    <input
                      id="assistant-budget"
                      className="field"
                      inputMode="decimal"
                      placeholder={`${settings.defaultMonthlyBudgetUsd.toFixed(2)} (default)`}
                      value={form.monthlyBudget}
                      aria-invalid={Boolean(budgetError)}
                      onChange={(e) => setForm({ ...form, monthlyBudget: e.target.value })}
                    />
                    {budgetError ? <span className="block font-normal text-rose-800" role="alert">{budgetError}</span> : null}
                  </label>
                  <label className="block space-y-1 text-xs font-semibold" htmlFor="assistant-daily">
                    <span>Daily limit per person (USD, optional)</span>
                    <input
                      id="assistant-daily"
                      className="field"
                      inputMode="decimal"
                      placeholder="No daily limit"
                      value={form.dailyLimit}
                      aria-invalid={Boolean(dailyError)}
                      onChange={(e) => setForm({ ...form, dailyLimit: e.target.value })}
                    />
                    {dailyError ? <span className="block font-normal text-rose-800" role="alert">{dailyError}</span> : null}
                  </label>
                </div>

                <fieldset className="text-xs">
                  <legend className="font-semibold">When a limit is reached</legend>
                  <div className="mt-1 flex flex-wrap gap-4">
                    <label className="flex items-center gap-2">
                      <input type="radio" name="assistant-at-limit" checked={form.atLimit === 'Stop'} onChange={() => setForm({ ...form, atLimit: 'Stop' })} />
                      Stop answering (recommended)
                    </label>
                    <label className="flex items-center gap-2">
                      <input type="radio" name="assistant-at-limit" checked={form.atLimit === 'Warn'} onChange={() => setForm({ ...form, atLimit: 'Warn' })} />
                      Keep answering and warn
                    </label>
                  </div>
                </fieldset>

                <label className="flex items-start gap-3 text-sm">
                  <input
                    type="checkbox"
                    className="mt-1"
                    checked={form.requireSecondApprover}
                    onChange={(e) => setForm({ ...form, requireSecondApprover: e.target.checked })}
                  />
                  <span>
                    <span className="font-semibold">A different person must approve revisions drafted with the assistant</span>
                    <span className="mt-1 block text-xs text-[var(--muted)]">Turn this off if you're the only Owner or Admin, or you won't be able to approve them.</span>
                  </span>
                </label>

                <div className="flex flex-wrap items-center gap-3">
                  <button className="btn btn-primary" disabled={saving || Boolean(budgetError || dailyError)}>
                    {saving ? 'Saving…' : 'Save settings'}
                  </button>
                  {notice ? <span className="text-sm text-teal-800" role="status">{notice}</span> : null}
                </div>
              </form>
            )}

            {settings.canManage ? (
              <section className="rounded-xl border border-[var(--line)] bg-white px-4 py-3" aria-labelledby="assistant-test">
                <h4 id="assistant-test" className="text-sm font-semibold">Check that it works</h4>
                <p className="mt-1 text-xs text-[var(--muted)]">
                  Sends one very short request through the real path, so it's priced, billed and audited like any other. It costs a fraction of a cent.
                </p>
                <button type="button" className="btn btn-ghost mt-3" disabled={testing || !settings.enabled} onClick={runTest}>
                  {testing ? 'Checking…' : 'Test the assistant'}
                </button>
                {!settings.enabled ? <span className="ml-3 text-xs text-[var(--muted)]">Turn it on and save first.</span> : null}
                {testError ? <p className="mt-3 rounded-lg bg-rose-50 px-3 py-2 text-sm text-rose-800" role="alert">{testError}</p> : null}
                {test ? (
                  <div className="mt-3 space-y-1 text-sm" role="status">
                    <p className="rounded-lg border-l-4 border-teal-500 bg-teal-50/60 px-3 py-2">{test.reply}</p>
                    <p className="text-xs text-[var(--muted)]">
                      {test.provider}/{test.model} · {test.inputTokens + test.outputTokens} tokens · provider cost {usd(test.providerCostUsd)} · billed {usd(test.billedUsd)}
                    </p>
                    {test.failedOverFrom ? (
                      <p className="text-xs text-amber-800" role="alert">
                        Answered by the fallback provider: {test.failedOverFrom}
                      </p>
                    ) : null}
                    {test.warning ? <p className="text-xs text-amber-800">{test.warning}</p> : null}
                  </div>
                ) : null}
              </section>
            ) : null}
          </>
        )}
      </div>
    </Panel>
  );
}
