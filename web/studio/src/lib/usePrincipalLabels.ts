import { useCallback, useEffect, useState } from 'react';
import { useAuth } from '../auth/AuthContext';
import { apiFetch } from './api';
import { shortId } from './format';
import type { AgentPrincipal } from './types';
import { useWorkspace } from '../workspace/WorkspaceContext';

/**
 * Turns a principal id into something a reviewer recognises: "You", an agent by name, a teammate by role. Ids stay
 * available as a fallback, but nobody should have to decode eight hex digits to know who wrote a revision.
 */
export function usePrincipalLabels(): (id?: string | null) => string {
  const { principalId } = useAuth();
  const { tenantId, live, members } = useWorkspace();
  const [agents, setAgents] = useState<AgentPrincipal[]>([]);
  const [assistantId, setAssistantId] = useState<string | null>(null);

  useEffect(() => {
    if (!live || !tenantId) {
      setAgents([]);
      setAssistantId(null);
      return;
    }
    let cancelled = false;
    apiFetch<AgentPrincipal[]>(`/tenants/${tenantId}/agents`)
      .then((list) => {
        if (!cancelled) setAgents(Array.isArray(list) ? list : []);
      })
      .catch(() => {
        if (!cancelled) setAgents([]);
      });
    apiFetch<{ assistantPrincipalId?: string | null }>(`/tenants/${tenantId}/assistant/settings`)
      .then((settings) => {
        if (!cancelled) setAssistantId(settings?.assistantPrincipalId ?? null);
      })
      .catch(() => {
        if (!cancelled) setAssistantId(null);
      });
    return () => {
      cancelled = true;
    };
  }, [live, tenantId]);

  return useCallback(
    (id?: string | null) => {
      if (!id || /^0{8}-0{4}-0{4}-0{4}-0{12}$/.test(id)) return 'Studio';
      if (id === principalId) return 'You';
      if (assistantId && id === assistantId) return 'DevWeave assistant';
      const agent = agents.find((entry) => entry.id === id);
      if (agent) return `${agent.alias?.trim() || agent.email.split('@')[0]} (agent)`;
      const member = members.find((entry) => entry.principalId === id);
      if (member) return `A project ${member.role.toLowerCase()}`;
      return shortId(id);
    },
    [principalId, agents, members, assistantId],
  );
}
