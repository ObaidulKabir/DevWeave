import { useEffect, useState } from 'react';
import { apiFetch } from './api';

export interface SchemaChoice {
  namespace: string;
  version: string;
}

/**
 * The knowledge types the platform currently has an active schema for, the same list the Knowledge page offers.
 * Choosing from it instead of typing a typeId removes spelling and casing mismatches at the source. The list is
 * empty until it loads or when it cannot be read, in which case callers fall back to free text.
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
        if (!cancelled) setSchemas(Array.isArray(list) ? list : []);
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
