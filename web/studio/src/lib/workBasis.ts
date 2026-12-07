import { isObject } from './schemaForm';

/** Fields that say in a sentence what an item is, whatever its type calls it. */
const GIST = ['description', 'statement', 'summary', 'purpose', 'responsibility', 'objective', 'meaning', 'definition', 'decision', 'question'];
const CRITERIA = ['acceptanceCriteria', 'acceptance', 'criteria'];

/** What a design item says it is, in its own words. */
export function gistOf(content: unknown): string | null {
  if (!isObject(content)) return null;
  for (const name of GIST) {
    const value = content[name];
    if (typeof value === 'string' && value.trim()) return value.trim();
  }
  return null;
}

/** How to tell that the item is met: its acceptance criteria as plain sentences, however its type writes them down. */
export function criteriaOf(content: unknown): string[] {
  if (!isObject(content)) return [];
  for (const name of CRITERIA) {
    const value = content[name];
    if (typeof value === 'string' && value.trim()) return [value.trim()];
    if (Array.isArray(value)) {
      const rows = value.map(criterion).filter((row): row is string => Boolean(row));
      if (rows.length > 0) return rows;
    }
  }
  return [];
}

function criterion(entry: unknown): string | null {
  if (typeof entry === 'string') return entry.trim() || null;
  if (!isObject(entry)) return null;
  const said = ['statement', 'criterion', 'description', 'text'].map((name) => entry[name]).find((value) => typeof value === 'string' && value.trim());
  if (typeof said === 'string') return said.trim();
  const [given, when, then] = ['given', 'when', 'then'].map((name) => (typeof entry[name] === 'string' ? (entry[name] as string).trim() : ''));
  return then ? [given && `Given ${given}`, when && `when ${when}`, `then ${then}`].filter(Boolean).join(', ') : null;
}
