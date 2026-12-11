import { useState } from 'react';
import { versionName, WORK_EFFECTS } from '../lib/plan';
import type { PlanVersionAdvice, PlanVersionKind } from '../lib/types';
import { StateSentence } from './StateBadge';

const MEANS: Record<PlanVersionKind, string> = {
  Minor: 'Additions and details. Work goes on; only work whose own requirement changed waits until its agent has read it.',
  Major: 'A new direction. Work the change reaches stops until you decide. All other work goes on.',
};

/** Minor or major, with what DevWeave suggests and what each does to the work that is going on. */
export function PlanVersionChoice({ advice, chosen, onChoose }: {
  advice: PlanVersionAdvice;
  chosen: PlanVersionKind;
  onChoose: (kind: PlanVersionKind) => void;
}) {
  const [all, setAll] = useState(false);
  const choice = advice.choices.find((option) => option.kind === chosen) ?? advice.choices[0];
  const effects = choice?.effects ?? [];
  const groups = WORK_EFFECTS.map((group) => ({ ...group, work: effects.filter((entry) => entry.effect === group.effect) })).filter((group) => group.work.length > 0);

  return (
    <div className="space-y-3">
      {advice.choices.length > 1 ? (
        <fieldset>
          <legend className="text-sm font-semibold">How big is this change?</legend>
          <div className="mt-2 grid gap-2 sm:grid-cols-2">
            {advice.choices.map((option) => (
              <label key={option.kind} className={`flex cursor-pointer gap-3 rounded-xl border px-3 py-3 text-sm ${option.kind === chosen ? 'border-[var(--signal)] bg-teal-50/60' : 'border-[var(--line)]'}`}>
                <input type="radio" name="version-kind" className="mt-1" checked={option.kind === chosen} onChange={() => onChoose(option.kind)} />
                <span>
                  <span className="font-semibold">{option.kind === 'Minor' ? 'Minor' : 'Major'}: version {versionName(option.version, null)}</span>
                  {option.kind === advice.suggested ? <span className="ml-2 text-xs font-semibold text-[var(--signal)]">Suggested</span> : null}
                  <span className="mt-1 block text-xs text-[var(--muted)]">{MEANS[option.kind]}</span>
                </span>
              </label>
            ))}
          </div>
          <p className="mt-2 text-xs text-[var(--muted)]">Suggested because: {advice.why}</p>
        </fieldset>
      ) : null}

      {advice.choices.length > 1 ? (
        <section aria-label="What happens to running work">
          <h3 className="text-sm font-semibold">What happens to running work</h3>
          {groups.length === 0 ? <p className="mt-1 text-sm text-[var(--muted)]">No work is running, so nothing stops.</p> : (
            <ul className="mt-2 space-y-2">
              {groups.map((group) => {
                const shown = all ? group.work : group.work.slice(0, 4);
                return (
                  <li key={group.effect} className="rounded-lg border border-[var(--line)] px-3 py-2">
                    <StateSentence text={`${group.title} (${group.work.length})`} tone={group.tone} />
                    <ul className="mt-2 space-y-1 text-sm">
                      {shown.map((entry) => (
                        <li key={entry.workPackageId} className="break-words">
                          {entry.objective}
                          {group.effect === 'GoesOn' ? null : <span className="block text-xs text-[var(--muted)]">{entry.why}</span>}
                        </li>
                      ))}
                    </ul>
                    {group.work.length > shown.length ? (
                      <button type="button" className="mt-1 text-xs font-semibold text-[var(--signal)] hover:underline" onClick={() => setAll(true)}>Show all {group.work.length}</button>
                    ) : null}
                  </li>
                );
              })}
            </ul>
          )}
        </section>
      ) : null}
    </div>
  );
}
