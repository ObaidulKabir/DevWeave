import { useEffect, useState } from 'react';
import { apiFetch } from './api';

export interface TenantFigures {
  id: string;
  name: string;
  registeredAt: string;
  members: number;
  projects: number;
  lastActivityAt?: string | null;
}

export interface ProjectFigures {
  tenantId: string;
  projectId: string;
  name: string;
  planLocked: boolean;
  openWork: number;
  stuckWork: number;
  workToCheck: number;
  designToApprove: number;
  oldestWaitingSince?: string | null;
  agentLastHeardAt?: string | null;
  finishedLast30Days: number;
}

export interface PlatformFigures {
  tenants: TenantFigures[];
  projects: ProjectFigures[];
}

const DAY = 86_400_000;
/** A decision is late after this long, and work nobody has touched an agent about after this long. */
export const WAITING_DAYS = 3;
export const SILENT_DAYS = 7;

/** Why a project may not be working for its owner, in words. Empty when nothing shows that. */
export function troubles(project: ProjectFigures, now = Date.now()): string[] {
  const age = (at: string) => Math.floor((now - new Date(at).getTime()) / DAY);
  const found: string[] = [];
  if (project.stuckWork > 0) found.push(`${project.stuckWork} ${project.stuckWork === 1 ? 'piece of work is' : 'pieces of work are'} stuck`);
  if (project.oldestWaitingSince && age(project.oldestWaitingSince) >= WAITING_DAYS) found.push(`a decision has waited ${age(project.oldestWaitingSince)} days`);
  if (project.openWork > 0) {
    if (!project.agentLastHeardAt) found.push('no agent has ever been heard from');
    else if (age(project.agentLastHeardAt) >= SILENT_DAYS) found.push(`no agent heard from for ${age(project.agentLastHeardAt)} days`);
  }
  return found;
}

/** Whether the caller runs the platform and the dashboard is on. False for everybody else, who are not told anything. */
export function usePlatformAccess(): boolean {
  const [open, setOpen] = useState(false);
  useEffect(() => {
    let gone = false;
    apiFetch<{ dashboard?: boolean }>('/platform/access')
      .then((answer) => !gone && setOpen(answer?.dashboard === true))
      .catch(() => undefined);
    return () => {
      gone = true;
    };
  }, []);
  return open;
}
