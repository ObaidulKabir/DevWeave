import { humanizeKey } from './content';

/**
 * Turns a knowledge type's JSON Schema into a form a person can fill in. The item's own schema decides which fields
 * exist and what they accept, so an item pinned to 1.0 never gets a field only 1.1 allows. The schema's own title,
 * description and examples label each field; the type's template adds help to versions that lack them and says how
 * a field is best entered. Anything the form cannot represent faithfully is edited as JSON for that field alone.
 */

export interface TemplateFieldView {
  name: string;
  label: string;
  help: string;
  input: 'text' | 'longText' | 'number' | 'date' | 'choice' | 'list' | 'table' | 'group' | 'yesNo';
  required: boolean;
  example?: unknown;
  choices?: string[] | null;
  columns?: TemplateFieldView[] | null;
}

export interface TemplateRelationView {
  code: string;
  direction: 'incoming' | 'outgoing' | string;
  with: string;
  why: string;
}

export interface TemplateView {
  typeId: string;
  schemaVersion: string;
  name: string;
  category: string;
  keyPrefix: string;
  useFor: string;
  notFor: string;
  fields: TemplateFieldView[];
  facets: TemplateFieldView[];
  checklist: string[];
  typicalRelations: TemplateRelationView[];
  readyToDecide: string[];
  readyToBuild: string[];
  example: unknown;
  note?: string;
}

export type FieldKind =
  | 'text'
  | 'longText'
  | 'number'
  | 'date'
  | 'choice'
  | 'boolean'
  | 'list'
  | 'table'
  | 'group'
  | 'map'
  | 'json';

export interface FormField {
  name: string;
  label: string;
  help?: string;
  example?: unknown;
  required: boolean;
  kind: FieldKind;
  /** The only values the schema accepts; on a list, the only entries. */
  choices?: string[];
  /** Values the template suggests for a free-text field. */
  suggestions?: string[];
  /** A text field whose schema also accepts a number: numeric input is stored as a number. */
  numeric?: boolean;
  /** Group members or table columns. */
  fields?: FormField[];
  minItems?: number;
  maxLength?: number;
}

type Schema = Record<string, unknown>;
type Obj = Record<string, unknown>;

const SCALAR_TYPES = new Set(['string', 'number', 'integer', 'boolean', 'null']);
const UNSUPPORTED_KEYWORDS = ['$ref', 'oneOf', 'anyOf', 'allOf', 'not', 'if', 'patternProperties', 'dependentSchemas'];
const SHORT_NAME = /(^id$|key$|name$|Name$|version|owner|Owner|status|Status|ref$|Ref$|unit$|level$|type$|Type$|severity|environment|priority|confidence|operator|aggregation|audience|category|source$|choice$)/;

export function isObject(value: unknown): value is Obj {
  return typeof value === 'object' && value !== null && !Array.isArray(value);
}

function typesOf(schema: Schema): string[] {
  const declared = schema.type;
  if (typeof declared === 'string') return [declared];
  if (Array.isArray(declared)) return declared.filter((entry): entry is string => typeof entry === 'string');
  if (Array.isArray(schema.enum) && schema.enum.every((entry) => typeof entry === 'string')) return ['string'];
  if (isObject(schema.properties)) return ['object'];
  return [];
}

function firstExample(schema: Schema): unknown {
  return Array.isArray(schema.examples) && schema.examples.length > 0 ? schema.examples[0] : undefined;
}

/** One field from its schema, with the template's hint for the same name when there is one. */
export function fieldFrom(name: string, schema: unknown, required: boolean, hint?: TemplateFieldView): FormField {
  const base = {
    name,
    label: hint?.label ?? (isObject(schema) && typeof schema.title === 'string' ? schema.title : humanizeKey(name)),
    help: (isObject(schema) && typeof schema.description === 'string' ? schema.description : undefined) ?? hint?.help,
    example: (isObject(schema) ? firstExample(schema) : undefined) ?? hint?.example,
    required,
  };
  if (!isObject(schema) || UNSUPPORTED_KEYWORDS.some((keyword) => keyword in schema)) return { ...base, kind: 'json' };

  const maxLength = typeof schema.maxLength === 'number' ? schema.maxLength : undefined;

  if (Array.isArray(schema.enum)) {
    return schema.enum.every((entry) => typeof entry === 'string')
      ? { ...base, kind: 'choice', choices: schema.enum as string[] }
      : { ...base, kind: 'json' };
  }

  const types = typesOf(schema).filter((type) => type !== 'null');
  if (types.length === 0) return { ...base, kind: 'json' };

  if (types.length > 1) {
    if (types.includes('string') && types.every((type) => SCALAR_TYPES.has(type))) {
      return { ...base, kind: 'text', numeric: types.includes('number') || types.includes('integer'), maxLength };
    }
    return { ...base, kind: 'json' };
  }

  switch (types[0]) {
    case 'string': {
      if (schema.format === 'date' || hint?.input === 'date') return { ...base, kind: 'date', maxLength };
      if (hint?.input === 'choice' && hint.choices?.length) {
        return { ...base, kind: 'text', suggestions: hint.choices, maxLength };
      }
      const short = hint ? hint.input === 'text' : (maxLength !== undefined && maxLength <= 200) || SHORT_NAME.test(name);
      return { ...base, kind: short ? 'text' : 'longText', maxLength };
    }
    case 'number':
    case 'integer':
      return { ...base, kind: 'number' };
    case 'boolean':
      return { ...base, kind: 'boolean' };
    case 'array': {
      const items = schema.items;
      const minItems = typeof schema.minItems === 'number' ? schema.minItems : undefined;
      if (!isObject(items)) return { ...base, kind: 'json' };
      const itemTypes = typesOf(items);
      if (itemTypes.length === 1 && itemTypes[0] === 'string' && !UNSUPPORTED_KEYWORDS.some((k) => k in items)) {
        const choices = Array.isArray(items.enum) ? (items.enum as string[]) : undefined;
        return { ...base, kind: 'list', choices, minItems };
      }
      if (itemTypes.length === 1 && itemTypes[0] === 'object' && isObject(items.properties)) {
        const columns = groupFields(items, hint?.columns ?? undefined);
        if (!columns) return { ...base, kind: 'json' };
        return { ...base, kind: 'table', fields: columns, minItems };
      }
      return { ...base, kind: 'json' };
    }
    case 'object': {
      if (isObject(schema.properties) && Object.keys(schema.properties).length > 0) {
        const members = groupFields(schema, hint?.columns ?? undefined);
        return members ? { ...base, kind: 'group', fields: members } : { ...base, kind: 'json' };
      }
      return mapAccepts(schema) ? { ...base, kind: 'map' } : { ...base, kind: 'json' };
    }
    default:
      return { ...base, kind: 'json' };
  }
}

/** An object with no named properties whose values may be plain text: a list of name and value pairs. */
function mapAccepts(schema: Schema): boolean {
  const extra = schema.additionalProperties;
  if (extra === false) return false;
  if (extra === undefined || extra === true) return true;
  if (!isObject(extra)) return false;
  const types = typesOf(extra);
  return types.includes('string') && types.every((type) => SCALAR_TYPES.has(type));
}

/** The members of an object schema, in the template's order first, then the schema's. */
function groupFields(schema: Schema, hints?: TemplateFieldView[]): FormField[] | null {
  const properties = schema.properties;
  if (!isObject(properties)) return null;
  const required = new Set(Array.isArray(schema.required) ? (schema.required as string[]) : []);
  const hintByName = new Map((hints ?? []).map((hint) => [hint.name, hint]));
  const order = [
    ...(hints ?? []).map((hint) => hint.name).filter((name) => name in properties),
    ...Object.keys(properties).filter((name) => !hintByName.has(name)),
  ];
  return order.map((name) => fieldFrom(name, properties[name], required.has(name), hintByName.get(name)));
}

/**
 * The form for a whole document, or null when the schema is not one the form can represent (the JSON editor is
 * then the only way to edit it). The shared facets come last.
 */
export function buildForm(schemaDocument: unknown, template?: TemplateView | null): FormField | null {
  if (!isObject(schemaDocument)) return null;
  const hints: TemplateFieldView[] = [...(template?.fields ?? [])];
  if (template?.facets?.length) {
    hints.push({ name: 'facets', label: 'Facets', help: '', input: 'group', required: false, columns: template.facets });
  }
  const root = fieldFrom('', schemaDocument, true, undefined);
  if (root.kind === 'group') {
    const members = groupFields(schemaDocument, hints) ?? [];
    const facets = members.filter((field) => field.name === 'facets');
    return { ...root, fields: [...members.filter((field) => field.name !== 'facets'), ...facets] };
  }
  return root.kind === 'map' ? root : null;
}

const KIND_OF_INPUT: Record<TemplateFieldView['input'], FieldKind> = {
  text: 'text',
  longText: 'longText',
  number: 'number',
  date: 'date',
  choice: 'choice',
  list: 'list',
  table: 'table',
  group: 'group',
  yesNo: 'boolean',
};

/** A form from fields alone, for content whose rules are exactly its fields, such as a relation's details. */
export function formFromFields(fields: TemplateFieldView[]): FormField {
  const field = (view: TemplateFieldView): FormField => ({
    name: view.name,
    label: view.label,
    help: view.help,
    example: view.example ?? undefined,
    required: view.required,
    kind: KIND_OF_INPUT[view.input] ?? 'text',
    choices: view.choices ?? undefined,
    fields: view.columns?.map(field),
  });
  return { name: '', label: '', required: true, kind: 'group', fields: fields.map(field) };
}

/** Whether a value counts as filled in. */
export function isEmpty(value: unknown): boolean {
  if (value === undefined || value === null) return true;
  if (typeof value === 'string') return value.trim() === '';
  if (Array.isArray(value)) return value.length === 0;
  if (isObject(value)) return Object.keys(value).length === 0;
  return false;
}

/** What a new, untouched field holds. */
export function blankValue(field: FormField, exampleRow?: unknown): unknown {
  switch (field.kind) {
    case 'boolean':
      return false;
    case 'list':
      return field.minItems ? Array.from({ length: field.minItems }, () => '') : [];
    case 'table':
      return field.minItems ? Array.from({ length: field.minItems }, (_, index) => blankRow(field, [], index, exampleRow)) : [];
    case 'group':
    case 'map':
      return blankObject(field);
    case 'json':
      return undefined;
    default:
      return '';
  }
}

function blankObject(field: FormField): Obj {
  const out: Obj = {};
  for (const member of field.fields ?? []) {
    if (member.required) out[member.name] = blankValue(member);
  }
  return out;
}

/**
 * A new table row. An `id` column continues the numbering already used ("AC-2" after "AC-1"), or the example's
 * prefix for the first row, so people do not have to invent ids.
 */
export function blankRow(field: FormField, rows: unknown[], index = rows.length, exampleRow?: unknown): Obj {
  const row = blankObject(field);
  const idColumn = field.fields?.find((member) => member.name === 'id' && (member.kind === 'text' || member.kind === 'longText'));
  if (idColumn) row.id = nextId(rows, index, field.example ?? exampleRow);
  return row;
}

function nextId(rows: unknown[], index: number, example: unknown): string {
  const pattern = /^(.*?)(\d+)$/;
  let prefix: string | null = null;
  let highest = 0;
  for (const row of rows) {
    const id = isObject(row) && typeof row.id === 'string' ? row.id : '';
    const match = pattern.exec(id);
    if (match) {
      prefix ??= match[1];
      if (match[1] === prefix) highest = Math.max(highest, Number(match[2]));
    }
  }
  if (prefix === null) {
    const sample = Array.isArray(example) ? example[0] : example;
    const sampleId = isObject(sample) && typeof sample.id === 'string' ? sample.id : '';
    const match = pattern.exec(sampleId);
    prefix = match ? match[1] : '';
    if (!prefix) return '';
    return `${prefix}${index + 1}`;
  }
  return `${prefix}${highest + 1}`;
}

/** The starting content for a new item: its required fields, empty. */
export function initialContent(form: FormField): Obj {
  return blankObject(form);
}

/**
 * The document to save: optional fields left empty are dropped, so an untouched optional choice or date does not
 * fail validation. Required fields stay, even empty, so the server names what is missing. Fields the form does not
 * know are kept as they are.
 */
export function prune(value: unknown, field: FormField): unknown {
  switch (field.kind) {
    case 'group': {
      if (!isObject(value)) return value;
      const out: Obj = { ...value };
      for (const member of field.fields ?? []) {
        if (!(member.name in out)) continue;
        const next = prune(out[member.name], member);
        if (!member.required && isEmpty(next)) delete out[member.name];
        else out[member.name] = next;
      }
      return out;
    }
    case 'table':
      return Array.isArray(value) ? value.map((row) => prune(row, { ...field, kind: 'group' })) : value;
    case 'list':
      return Array.isArray(value) ? value.filter((entry) => !(typeof entry === 'string' && entry.trim() === '')) : value;
    case 'map':
      return isObject(value) ? Object.fromEntries(Object.entries(value).filter(([key]) => key.trim() !== '')) : value;
    default:
      return value;
  }
}

/** Labels of required fields that are still empty, nested ones as "Metric › Unit" or "Acceptance criteria 2 › Id". */
export function missingRequired(value: unknown, field: FormField, trail: string[] = []): string[] {
  const missing: string[] = [];
  if (field.kind === 'group' && isObject(value)) {
    for (const member of field.fields ?? []) {
      const entry = value[member.name];
      const path = [...trail, member.label];
      if (member.required && isEmpty(entry) && !(member.kind === 'boolean')) {
        missing.push(path.join(' › '));
        continue;
      }
      missing.push(...missingRequired(entry, member, path));
    }
  } else if (field.kind === 'group' && field.required && !isObject(value)) {
    missing.push(trail.join(' › '));
  } else if (field.kind === 'table' && Array.isArray(value)) {
    value.forEach((row, index) => {
      const label = `${singularLabel(field.label)} ${index + 1}`;
      missing.push(...missingRequired(row, { ...field, kind: 'group' }, [...trail.slice(0, -1), label]));
    });
  }
  return missing;
}

/** "Acceptance criteria" -> "Acceptance criterion", "Error cases" -> "Error case": how one row of a table is named. */
export function singularLabel(label: string): string {
  if (/criteria$/i.test(label)) return label.replace(/a$/i, 'on');
  if (/ies$/i.test(label)) return label.replace(/ies$/i, 'y');
  if (/[^s]s$/i.test(label)) return label.slice(0, -1);
  return label;
}

/** Top-level names in the content that the schema does not describe; the form keeps them untouched. */
export function unknownFields(value: unknown, form: FormField): string[] {
  if (!isObject(value) || form.kind !== 'group') return [];
  const known = new Set((form.fields ?? []).map((field) => field.name));
  return Object.keys(value).filter((key) => !known.has(key));
}

/** How a stored value reads in a single-line text box. */
export function asText(value: unknown): string {
  if (value === undefined || value === null) return '';
  if (typeof value === 'string') return value;
  return String(value);
}

/** Text typed into a field, stored as the schema expects. */
export function fromText(text: string, field: FormField): unknown {
  if (field.kind === 'number') {
    if (text.trim() === '') return '';
    const parsed = Number(text);
    return Number.isFinite(parsed) ? parsed : text;
  }
  if (field.numeric && /^-?\d+(\.\d+)?$/.test(text.trim())) return Number(text.trim());
  return text;
}

/** "e.g. …" text for an example value. */
export function exampleText(example: unknown): string | null {
  if (example === undefined || example === null) return null;
  if (typeof example === 'string') return example;
  if (typeof example === 'number' || typeof example === 'boolean') return String(example);
  if (Array.isArray(example) && example.every((entry) => typeof entry === 'string')) return example.join('; ');
  return null;
}
