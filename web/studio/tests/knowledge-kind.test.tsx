import { render, screen } from '@testing-library/react';
import { describe, expect, it } from 'vitest';
import { KnowledgeKindMark } from '../src/components/KnowledgeKindMark';
import { knowledgeKind } from '../src/lib/knowledgeKind';

const templates = [
  { typeId: 'experience.screen', name: 'Screen', category: 'Experience', useFor: 'A page someone uses.' },
  { typeId: 'strategy.goal', name: 'Goal', category: 'Strategy and scope', useFor: 'An outcome.' },
  { typeId: 'requirements.functional', name: 'Functional requirement', category: 'Requirements', useFor: 'One behaviour.' },
];

describe('knowledge kind', () => {
  it('gives each category its own colour and keeps the template name', () => {
    const screenKind = knowledgeKind('experience.screen', templates);
    const goal = knowledgeKind('strategy.goal', templates);
    const requirement = knowledgeKind('requirements.functional', templates);
    expect(screenKind.category).toBe('Experience');
    expect(screenKind.name).toBe('Screen');
    expect(goal.category).toBe('Strategy and scope');
    expect(requirement.category).toBe('Requirements');
    expect(new Set([screenKind.accent, goal.accent, requirement.accent]).size).toBe(3);
    expect(knowledgeKind('plan.module', templates).category).toBe('Architecture and data');
    expect(knowledgeKind('plan.goal', []).category).toBe('Strategy and scope');
    expect(knowledgeKind('plan.goal', []).name).toBe('Goal');
    expect(knowledgeKind('design.decision', []).category).toBe('Decisions');
    expect(knowledgeKind('plan.requirement', []).name).toBe('Functional requirement');
    expect(knowledgeKind('notes.free', templates).category).toBe('Other types');
  });

  it('shows the category and the template together', () => {
    render(<KnowledgeKindMark typeId="experience.screen" templates={templates} />);
    const mark = screen.getByTitle('A page someone uses.');
    expect(mark.textContent).toContain('Experience');
    expect(mark.textContent).toContain('Screen');
  });
});
