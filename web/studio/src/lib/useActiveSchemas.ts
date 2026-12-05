import { useEffect, useState } from 'react';
import { apiFetch } from './api';

export interface SchemaChoice {
  namespace: string;
  version: string;
  isLatest?: boolean;
}

/** Keeps only the newest active version of each type: new items use it, while older items keep their own version. */
export function latestPerType(list: SchemaChoice[]): SchemaChoice[] {
  const flagged = list.filter((schema) => schema.isLatest !== false);
  const byType = new Map<string, SchemaChoice>();
  for (const schema of flagged) {
    const current = byType.get(schema.namespace);
    if (!current || compareVersions(schema.version, current.version) > 0) byType.set(schema.namespace, schema);
  }
  return [...byType.values()];
}

function compareVersions(left: string, right: string): number {
  const a = left.split('.').map((part) => Number.parseInt(part, 10) || 0);
  const b = right.split('.').map((part) => Number.parseInt(part, 10) || 0);
  for (let i = 0; i < Math.max(a.length, b.length); i += 1) {
    const diff = (a[i] ?? 0) - (b[i] ?? 0);
    if (diff !== 0) return diff;
  }
  return 0;
}

/**
 * The knowledge types the platform currently has an active schema for, newest version only, the same list the
 * Knowledge page offers. Choosing from it instead of typing a typeId removes spelling and casing mismatches at the
 * source. The list is empty until it loads or when it cannot be read, in which case callers fall back to free text.
 */
export function useActiveSchemas(live: boolean): SchemaChoice[] {
  const [schemas, setSchemas] = useState<SchemaChoice[]>([]);

  useEffect(() => {
    if (!live) {
      setSchemas([]);
      return;
    }
    let cancelled = false;
    apiFetch<SchemaChoice[]>('/schemas/discover')
      .then((list) => {
        if (!cancelled) setSchemas(Array.isArray(list) ? latestPerType(list) : []);
      })
      .catch(() => {
        if (!cancelled) setSchemas([]);
      });
    return () => {
      cancelled = true;
    };
  }, [live]);

  return schemas;
}
