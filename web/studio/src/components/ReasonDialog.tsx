import { ReactNode, useEffect, useState } from 'react';
import { createPortal } from 'react-dom';
import { ConfirmDialog } from './ConfirmDialog';

/**
 * Asks for a reason before something that others will notice. The reason is kept with the decision, so it is the person's own:
 * nothing is filled in for them.
 */
export function ReasonDialog({ open, title, body, placeholder, confirmLabel, danger = false, busy = false, refused, onConfirm, onCancel }: {
  open: boolean;
  title: string;
  body: ReactNode;
  placeholder?: string;
  confirmLabel: string;
  danger?: boolean;
  busy?: boolean;
  refused?: ReactNode;
  onConfirm: (reason: string) => void;
  onCancel: () => void;
}) {
  const [reason, setReason] = useState('');
  useEffect(() => {
    if (open) setReason('');
  }, [open]);
  // A panel blurs what is behind it, which would keep the dialog inside the panel. So it goes on the page itself.
  return createPortal(
    <ConfirmDialog
      open={open}
      title={title}
      danger={danger}
      busy={busy}
      ready={reason.trim() !== ''}
      confirmLabel={confirmLabel}
      onCancel={onCancel}
      onConfirm={() => onConfirm(reason.trim())}
      body={(
        <>
          {body}
          <label className="mt-4 block text-xs font-semibold text-[var(--ink)]">
            Why
            <textarea className="field mt-1 w-full font-normal" rows={2} maxLength={500} value={reason} placeholder={placeholder} onChange={(event) => setReason(event.target.value)} />
          </label>
          {refused}
        </>
      )}
    />,
    document.body,
  );
}
