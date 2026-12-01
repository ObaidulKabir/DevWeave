import { ReactNode, useId, useState } from 'react';

/**
 * Agents design the project and push it into DevWeave: knowledge, relations, work and the outline. A tenant admin
 * normally reviews, approves and runs it by selecting and clicking, not by typing. The forms that author or
 * restructure that design stay available, but behind this switch, so opening one is a deliberate decision to
 * change the design or the working procedure rather than the default way to get work done.
 */
export function DesignChangeGate({
  title = 'Change the design yourself',
  summary = 'Agents design and push this. Open it only when you decide to change the design or the working procedure.',
  children,
}: {
  title?: string;
  summary?: string;
  children: ReactNode;
}) {
  const [open, setOpen] = useState(false);
  const regionId = useId();

  return (
    <div className="rounded-xl border border-dashed border-[var(--line)] bg-[var(--mist)]/30">
      <div className="flex flex-wrap items-center justify-between gap-3 px-4 py-3">
        <div className="min-w-0 flex-1">
          <p className="text-sm font-semibold text-[var(--ink)]">{title}</p>
          <p className="mt-0.5 text-xs text-[var(--muted)]">{summary}</p>
        </div>
        <button
          type="button"
          className="btn btn-ghost px-3 py-1.5 text-xs"
          aria-expanded={open}
          aria-controls={regionId}
          onClick={() => setOpen((current) => !current)}
        >
          {open ? 'Close' : 'Open'}
        </button>
      </div>
      {open ? (
        <div id={regionId} className="border-t border-dashed border-[var(--line)]">
          {children}
        </div>
      ) : null}
    </div>
  );
}
