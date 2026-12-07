import { knowledgeTypeLabel } from './content';

/** Catalogue order, then anything the platform has not given a design template. */
export const KNOWLEDGE_CATEGORIES = [
  'Strategy and scope',
  'Decisions',
  'Domain',
  'Requirements',
  'Behaviour',
  'Experience',
  'Architecture and data',
  'Security and access',
  'Quality and verification',
  'Delivery and operations',
] as const;

export const OTHER_KNOWLEDGE_CATEGORY = 'Other types';

export interface KnowledgeKindSource {
  typeId: string;
  name: string;
  category: string;
  useFor?: string;
}

export interface KnowledgeKind {
  typeId: string;
  name: string;
  category: string;
  useFor: string | null;
  accent: string;
  chip: string;
  band: string;
}

const STYLE: Record<string, Pick<KnowledgeKind, 'accent' | 'chip' | 'band'>> = {
  'Strategy and scope': {
    accent: '#0f766e',
    chip: 'border-teal-300 bg-teal-50 text-teal-950',
    band: 'border-l-teal-700',
  },
  Decisions: {
    accent: '#b45309',
    chip: 'border-amber-300 bg-amber-50 text-amber-950',
    band: 'border-l-amber-700',
  },
  Domain: {
    accent: '#0369a1',
    chip: 'border-sky-300 bg-sky-50 text-sky-950',
    band: 'border-l-sky-700',
  },
  Requirements: {
    accent: '#6d28d9',
    chip: 'border-violet-300 bg-violet-50 text-violet-950',
    band: 'border-l-violet-700',
  },
  Behaviour: {
    accent: '#4338ca',
    chip: 'border-indigo-300 bg-indigo-50 text-indigo-950',
    band: 'border-l-indigo-700',
  },
  Experience: {
    accent: '#a21caf',
    chip: 'border-fuchsia-300 bg-fuchsia-50 text-fuchsia-950',
    band: 'border-l-fuchsia-700',
  },
  'Architecture and data': {
    accent: '#0e7490',
    chip: 'border-cyan-300 bg-cyan-50 text-cyan-950',
    band: 'border-l-cyan-700',
  },
  'Security and access': {
    accent: '#9f1239',
    chip: 'border-rose-300 bg-rose-50 text-rose-950',
    band: 'border-l-rose-800',
  },
  'Quality and verification': {
    accent: '#047857',
    chip: 'border-emerald-300 bg-emerald-50 text-emerald-950',
    band: 'border-l-emerald-700',
  },
  'Delivery and operations': {
    accent: '#c2410c',
    chip: 'border-orange-300 bg-orange-50 text-orange-950',
    band: 'border-l-orange-700',
  },
  [OTHER_KNOWLEDGE_CATEGORY]: {
    accent: '#475569',
    chip: 'border-slate-300 bg-slate-100 text-slate-800',
    band: 'border-l-slate-500',
  },
};

export function categoryRank(category: string): number {
  const index = KNOWLEDGE_CATEGORIES.indexOf(category as (typeof KNOWLEDGE_CATEGORIES)[number]);
  return index === -1 ? KNOWLEDGE_CATEGORIES.length : index;
}

/** Older type ids still stored on items, read as the design template they stand for. */
const EARLIER_TYPE: Record<string, { typeId: string; name: string; category: string }> = {
  'plan.goal': { typeId: 'strategy.goal', name: 'Goal', category: 'Strategy and scope' },
  'plan.requirement': { typeId: 'requirements.functional', name: 'Functional requirement', category: 'Requirements' },
  'plan.acceptance': { typeId: 'requirements.functional', name: 'Functional requirement', category: 'Requirements' },
  'plan.criterion': { typeId: 'requirements.functional', name: 'Functional requirement', category: 'Requirements' },
  'plan.constraint': { typeId: 'requirements.constraint', name: 'Constraint', category: 'Requirements' },
  'plan.decision': { typeId: 'architecture.decision', name: 'Decision', category: 'Decisions' },
  'design.decision': { typeId: 'architecture.decision', name: 'Decision', category: 'Decisions' },
  'plan.module': { typeId: 'architecture.component', name: 'Component', category: 'Architecture and data' },
  'plan.component': { typeId: 'architecture.component', name: 'Component', category: 'Architecture and data' },
  'design.component': { typeId: 'architecture.component', name: 'Component', category: 'Architecture and data' },
  'plan.specification': { typeId: 'specification.technical', name: 'Technical specification', category: 'Architecture and data' },
  'plan.design': { typeId: 'specification.technical', name: 'Technical specification', category: 'Architecture and data' },
  'plan.architecture': { typeId: 'architecture.component', name: 'Component', category: 'Architecture and data' },
  'plan.implementation': { typeId: 'architecture.component', name: 'Component', category: 'Architecture and data' },
  'plan.test': { typeId: 'verification.test-case', name: 'Test case', category: 'Quality and verification' },
  'plan.test-case': { typeId: 'verification.test-case', name: 'Test case', category: 'Quality and verification' },
  'plan.verification': { typeId: 'verification.test-case', name: 'Test case', category: 'Quality and verification' },
};

/** The category, template name, and colours for one knowledge type. */
export function knowledgeKind(typeId: string | null | undefined, templates: readonly KnowledgeKindSource[]): KnowledgeKind {
  const id = typeId ?? '';
  const earlier = EARLIER_TYPE[id];
  const template = templates.find((entry) => entry.typeId === id)
    ?? (earlier ? templates.find((entry) => entry.typeId === earlier.typeId) : undefined);
  const category = template?.category && STYLE[template.category]
    ? template.category
    : earlier?.category && STYLE[earlier.category]
      ? earlier.category
      : OTHER_KNOWLEDGE_CATEGORY;
  const style = STYLE[category] ?? STYLE[OTHER_KNOWLEDGE_CATEGORY];
  return {
    typeId: id,
    name: template?.name ?? earlier?.name ?? (id ? knowledgeTypeLabel(id) : 'Knowledge'),
    category,
    useFor: template?.useFor ?? null,
    ...style,
  };
}
