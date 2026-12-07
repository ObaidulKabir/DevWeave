import { useEffect, useState } from 'react';
import { apiFetch } from './api';
import { humanizeKey } from './content';
import type { TemplateFieldView, TemplateView } from './schemaForm';

/**
 * The platform's design catalogue as Studio reads it: each type's schema documents, its template, and how each
 * relation reads from either end. All three are platform-wide and change only on a deploy, so each is fetched once
 * per page load and shared.
 */

interface SchemaRecord {
  namespace: string;
  version: string;
  status?: string;
  document: string | Record<string, unknown>;
}

/** A relation as the platform describes it. An empty list of types means any type. */
export interface RelationTypeView {
  code: string;
  name?: string;
  phrase?: string | null;
  inversePhrase?: string | null;
  meaning?: string | null;
  group?: string | null;
  allowedSourceTypeIds?: string[];
  allowedTargetTypeIds?: string[];
  withinFamily?: boolean;
  direction?: string;
  offered?: boolean;
  /** What a relationship of this kind can say beyond its two ends. All optional. */
  details?: TemplateFieldView[] | null;
}

export interface RelationPhrase {
  phrase: string;
  inversePhrase: string | null;
}

/** A platform-wide list fetched once and shared; a failed request is forgotten so the next caller tries again. */
function cachedList<T>(path: string) {
  let request: Promise<T[]> | null = null;
  return {
    load(): Promise<T[]> {
      request ??= Promise.resolve()
        .then(() => apiFetch<T[] | undefined>(path))
        .then((list) => (Array.isArray(list) ? list : []))
        .catch((error) => {
          request = null;
          throw error;
        });
      return request;
    },
    reset() {
      request = null;
    },
  };
}

const schemaList = cachedList<SchemaRecord>('/schemas');
const templateList = cachedList<TemplateView>('/schemas/templates');
const relationTypeList = cachedList<RelationTypeView>('/relation-types');

/** Forget what was fetched (tests, or after signing in as someone else). */
export function resetCatalogueCache() {
  schemaList.reset();
  templateList.reset();
  relationTypeList.reset();
}

export type Loadable<T> = { status: 'loading' } | { status: 'ready'; value: T } | { status: 'failed' };

/** The JSON Schema an item of this type and version is validated against; null when there is none. */
export function useSchemaDocument(typeId: string | null | undefined, version: string | null | undefined): Loadable<Record<string, unknown> | null> {
  const [state, setState] = useState<Loadable<Record<string, unknown> | null>>({ status: 'loading' });
  useEffect(() => {
    if (!typeId || !version) {
      setState({ status: 'ready', value: null });
      return;
    }
    let cancelled = false;
    setState({ status: 'loading' });
    schemaList.load()
      .then((list) => {
        if (cancelled) return;
        const match = list.find((schema) => schema.namespace === typeId && schema.version === version);
        let document: Record<string, unknown> | null = null;
        if (match) {
          try {
            const parsed = typeof match.document === 'string' ? JSON.parse(match.document) : match.document;
            document = parsed && typeof parsed === 'object' ? parsed : null;
          } catch {
            document = null;
          }
        }
        setState({ status: 'ready', value: document });
      })
      .catch(() => {
        if (!cancelled) setState({ status: 'failed' });
      });
    return () => {
      cancelled = true;
    };
  }, [typeId, version]);
  return state;
}

/** Every template, for pickers that describe the types. Empty until loaded or when it cannot be read. */
export function useTemplates(): TemplateView[] {
  const [templates, setTemplates] = useState<TemplateView[]>([]);
  useEffect(() => {
    let cancelled = false;
    templateList.load()
      .then((list) => {
        if (!cancelled) setTemplates(list);
      })
      .catch(() => {
        if (!cancelled) setTemplates([]);
      });
    return () => {
      cancelled = true;
    };
  }, []);
  return templates;
}

/** The template for one type, or null when the type has none. */
export function useTemplate(typeId: string | null | undefined): TemplateView | null {
  const templates = useTemplates();
  return typeId ? templates.find((template) => template.typeId === typeId) ?? null : null;
}

/** Every registered relation. Empty until loaded or when it cannot be read. */
export function useRelationTypes(): RelationTypeView[] {
  const [types, setTypes] = useState<RelationTypeView[]>([]);
  useEffect(() => {
    let cancelled = false;
    relationTypeList
      .load()
      .then((list) => {
        if (!cancelled) setTypes(list);
      })
      .catch(() => {
        if (!cancelled) setTypes([]);
      });
    return () => {
      cancelled = true;
    };
  }, []);
  return types;
}

/** How each relation code reads from its source and from its target. */
export function useRelationPhrases(): Map<string, RelationPhrase> {
  const [phrases, setPhrases] = useState<Map<string, RelationPhrase>>(new Map());
  useEffect(() => {
    let cancelled = false;
    relationTypeList.load()
      .then((list) => {
        if (cancelled) return;
        setPhrases(
          new Map(
            list.map((type) => [
              type.code,
              { phrase: type.phrase || relationWords(type.code), inversePhrase: type.inversePhrase ?? null },
            ]),
          ),
        );
      })
      .catch(() => {
        if (!cancelled) setPhrases(new Map());
      });
    return () => {
      cancelled = true;
    };
  }, []);
  return phrases;
}

/** "depends_on" -> "depends on". */
export function relationWords(code: string): string {
  return humanizeKey(code).toLowerCase();
}

/**
 * A relationship read from the item being looked at: "This satisfies X" when it is the source, "This is satisfied
 * by X" when it is the target, or "X satisfies this" when the relation has no inverse wording.
 */
export function describeEdge(code: string, outgoing: boolean, phrases: Map<string, RelationPhrase>): { lead: string; trail: string } {
  const known = phrases.get(code);
  const phrase = known?.phrase ?? relationWords(code);
  if (outgoing) return { lead: `This ${phrase}`, trail: '' };
  if (known?.inversePhrase) return { lead: `This ${known.inversePhrase}`, trail: '' };
  return { lead: '', trail: `${phrase} this` };
}
