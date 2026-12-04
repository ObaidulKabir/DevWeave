export type ProjectRelation = 'Design' | 'Execution' | 'Solo' | 'Other';

type RelationGrant = {
  status: string;
  capability: string;
  projectId?: string | null;
  expiresAt?: string | null;
};

function approved(grant: RelationGrant): boolean {
  if (grant.status !== 'Approved') return false;
  return !grant.expiresAt || new Date(grant.expiresAt).getTime() > Date.now();
}

/** How an agent relates to one application, from the approved grants that cover it. */
export function projectRelation(grants: RelationGrant[], projectId?: string): ProjectRelation | null {
  if (!projectId) return null;
  const capabilities = new Set(
    grants
      .filter((grant) => approved(grant) && (!grant.projectId || grant.projectId === projectId))
      .map((grant) => grant.capability),
  );
  if (capabilities.size === 0) return null;
  const design = capabilities.has('WriteKnowledge');
  const execution = capabilities.has('ExecuteWorkflow');
  if (design && execution) return 'Solo';
  if (design) return 'Design';
  if (execution) return 'Execution';
  return 'Other';
}
