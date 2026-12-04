import { describe, expect, it } from 'vitest';
import { projectRelation } from '../src/lib/agentRelation';

const project = 'app-1';

describe('projectRelation', () => {
  it('labels design, execution, solo, and other from grants that cover the application', () => {
    expect(projectRelation([{ status: 'Approved', capability: 'WriteKnowledge', projectId: project }], project)).toBe('Design');
    expect(projectRelation([{ status: 'Approved', capability: 'ExecuteWorkflow', projectId: project }], project)).toBe('Execution');
    expect(
      projectRelation(
        [
          { status: 'Approved', capability: 'WriteKnowledge', projectId: project },
          { status: 'Approved', capability: 'ExecuteWorkflow', projectId: project },
        ],
        project,
      ),
    ).toBe('Solo');
    expect(projectRelation([{ status: 'Approved', capability: 'ReadKnowledge', projectId: project }], project)).toBe('Other');
  });

  it('counts a tenant-wide grant and ignores another application', () => {
    expect(projectRelation([{ status: 'Approved', capability: 'WriteKnowledge', projectId: null }], project)).toBe('Design');
    expect(projectRelation([{ status: 'Approved', capability: 'WriteKnowledge', projectId: 'other' }], project)).toBeNull();
    expect(projectRelation([{ status: 'Proposed', capability: 'WriteKnowledge', projectId: project }], project)).toBeNull();
  });
});
