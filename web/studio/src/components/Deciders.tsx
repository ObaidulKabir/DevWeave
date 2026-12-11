import { ReactNode } from 'react';
import { useWorkspace } from '../workspace/WorkspaceContext';

/**
 * What only an Owner or Admin of the project decides. They see it; everybody else sees who decides. While it is not known who the
 * reader is, it is shown, because the server checks it again anyway.
 */
export function Deciders({ children, instead = 'An Owner or Admin decides this.' }: {
  children: ReactNode;
  /** What somebody who may not decide reads. Null shows nothing at all. */
  instead?: string | null;
}) {
  const { project } = useWorkspace();
  if (project?.mayManage !== false) return <>{children}</>;
  return instead === null ? null : <p className="text-sm text-[var(--muted)]">{instead}</p>;
}
