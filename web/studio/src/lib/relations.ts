import { relationWords, type RelationTypeView } from './catalogue';
import { asText } from './schemaForm';
import type { KnowledgeItem, Relationship } from './types';

/**
 * Which relations can connect two items, read from the item a person is looking at. The server applies the same rules
 * and has the last word; this only keeps the form from offering what it would refuse.
 */

/** One way to connect this item to another: the relation, and whether this item is its source. */
export interface RelationOption {
  type: RelationTypeView;
  outgoing: boolean;
}

/** Two entities can be linked in more than one way (a delivery and a billing address), and an entity to itself. */
const REPEATABLE = 'associates_with';

const family = (typeId: string) => typeId.split('.')[0];

export function accepts(type: RelationTypeView, sourceTypeId: string, targetTypeId: string): boolean {
  const sources = type.allowedSourceTypeIds ?? [];
  const targets = type.allowedTargetTypeIds ?? [];
  if (sources.length > 0 && !sources.includes(sourceTypeId)) return false;
  if (targets.length > 0 && !targets.includes(targetTypeId)) return false;
  return !type.withinFamily || family(sourceTypeId) === family(targetTypeId);
}

/** Reads the same from both ends, so there is no second way round to offer. */
export function isSymmetric(type: RelationTypeView): boolean {
  return type.direction === 'Bidirectional';
}

/** How much a relation says about the two kinds of item: 0 names both, 1 names one, 2 any two of a family, 3 any two items. */
function vagueness(type: RelationTypeView): number {
  const named = Number((type.allowedSourceTypeIds ?? []).length > 0) + Number((type.allowedTargetTypeIds ?? []).length > 0);
  return named > 0 ? 2 - named : type.withinFamily ? 2 : 3;
}

/** Says something about these two kinds of item, rather than about any two items. */
export function isSpecific(type: RelationTypeView): boolean {
  return vagueness(type) < 3;
}

/**
 * Every relation that may connect the two items and is not recorded yet, the most specific first. When a relationship
 * is being changed, its own relation stays on offer.
 */
export function relationOptions(
  types: RelationTypeView[],
  item: KnowledgeItem,
  other: KnowledgeItem,
  edges: Relationship[],
  changing?: Relationship | null,
): RelationOption[] {
  const between = edges.filter(
    (edge) =>
      edge.status === 'Active' &&
      edge.id !== changing?.id &&
      ((edge.sourceItemId === item.id && edge.targetItemId === other.id) || (edge.sourceItemId === other.id && edge.targetItemId === item.id)),
  );
  const recorded = (type: RelationTypeView, sourceId: string) =>
    type.code !== REPEATABLE &&
    between.some((edge) => edge.relationTypeCode === type.code && (isSymmetric(type) || edge.sourceItemId === sourceId));

  const options: RelationOption[] = [];
  for (const type of types) {
    const current = changing?.relationTypeCode === type.code;
    if (type.offered === false && !current) continue;
    if (item.id === other.id) {
      if (type.code === REPEATABLE && accepts(type, item.typeId, item.typeId)) options.push({ type, outgoing: true });
      continue;
    }
    if (isSymmetric(type)) {
      // Keep which item comes first: the details say "from the first item to the second".
      const outgoing = !current || changing?.sourceItemId === item.id;
      const [source, target] = outgoing ? [item, other] : [other, item];
      if (accepts(type, source.typeId, target.typeId) && !recorded(type, source.id)) options.push({ type, outgoing });
      continue;
    }
    if (accepts(type, item.typeId, other.typeId) && !recorded(type, item.id)) options.push({ type, outgoing: true });
    if (accepts(type, other.typeId, item.typeId) && !recorded(type, other.id)) options.push({ type, outgoing: false });
  }
  // The sort is stable, so within each step the catalogue's order stays.
  return options.sort((a, b) => vagueness(a.type) - vagueness(b.type));
}

export function optionKey(option: RelationOption): string {
  return `${option.type.code}:${option.outgoing ? 'out' : 'in'}`;
}

/** The two items as one sentence, starting with this item wherever the relation has words for that. */
export function optionSentence(option: RelationOption, item: KnowledgeItem, other: KnowledgeItem): { subject: string; words: string; object: string } {
  const phrase = option.type.phrase || relationWords(option.type.code);
  if (option.outgoing) return { subject: item.title, words: phrase, object: other.title };
  if (!isSymmetric(option.type) && option.type.inversePhrase) return { subject: item.title, words: option.type.inversePhrase, object: other.title };
  return { subject: other.title, words: phrase, object: item.title };
}

/** A relationship's details in one line, in the order the relation lists them: "Protocol: HTTPS; Kind of call: async". */
export function describeDetails(
  code: string,
  details: Record<string, unknown> | null | undefined,
  types: RelationTypeView[],
): string | null {
  if (!details) return null;
  const fields = types.find((type) => type.code === code)?.details ?? [];
  const known = fields.filter((field) => field.name in details).map((field) => [field.label, details[field.name]] as const);
  const unknown = Object.entries(details).filter(([name]) => !fields.some((field) => field.name === name));
  const parts = [...known, ...unknown.map(([name, value]) => [relationWords(name), value] as const)].map(
    ([label, value]) => `${label}: ${say(value)}`,
  );
  return parts.length > 0 ? parts.join('; ') : null;
}

function say(value: unknown): string {
  if (typeof value === 'boolean') return value ? 'yes' : 'no';
  if (Array.isArray(value)) return value.map(say).join(', ');
  return asText(value);
}
