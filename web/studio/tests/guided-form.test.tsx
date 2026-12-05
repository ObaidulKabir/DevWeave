import { act, cleanup, fireEvent, render, screen, waitFor } from '@testing-library/react';
import { useState } from 'react';
import { MemoryRouter } from 'react-router-dom';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { ContentEditor } from '../src/components/ContentEditor';
import { GuidedForm } from '../src/components/GuidedForm';
import { KnowledgeContext } from '../src/components/KnowledgeContext';
import { resetCatalogueCache } from '../src/lib/catalogue';
import {
  blankRow,
  buildForm,
  initialContent,
  missingRequired,
  prune,
  type FormField,
  type TemplateView,
} from '../src/lib/schemaForm';

const apiFetch = vi.hoisted(() => vi.fn());
vi.mock('../src/lib/api', () => ({ apiFetch }));

const workspace = vi.hoisted(() => ({ value: {} as Record<string, unknown> }));
vi.mock('../src/workspace/WorkspaceContext', () => ({ useWorkspace: () => workspace.value }));

/** requirements.functional 1.0 exactly as the platform stores it. */
const functional10 = {
  $schema: 'https://json-schema.org/draft/2020-12/schema',
  type: 'object',
  additionalProperties: false,
  required: ['description', 'acceptanceCriteria'],
  properties: {
    description: { type: 'string', minLength: 1 },
    priority: { type: 'string' },
    rationale: { type: 'string' },
    acceptanceCriteria: {
      type: 'array',
      minItems: 1,
      items: {
        type: 'object',
        additionalProperties: false,
        required: ['id', 'statement'],
        properties: { id: { type: 'string', minLength: 1 }, statement: { type: 'string', minLength: 1 } },
      },
    },
    source: { type: 'string' },
  },
};

const facets = [
  { name: 'priority', label: 'Priority', help: 'How much it matters.', input: 'choice', required: false, choices: ['must', 'should', 'could', "won't"] },
  { name: 'effort', label: 'Effort', help: 'Rough size.', input: 'choice', required: false, choices: ['XS', 'S', 'M', 'L', 'XL'] },
  { name: 'tags', label: 'Tags', help: 'Short labels.', input: 'list', required: false },
] as TemplateView['facets'];

/** The 1.1 schema: 1.0 plus annotations, the error-cases table and the facets. */
const functional11 = {
  ...functional10,
  title: 'Functional requirement',
  properties: {
    ...functional10.properties,
    description: { type: 'string', minLength: 1, title: 'Description', description: 'What the product does.', examples: ['A customer can order a cake.'] },
    errorCases: {
      type: 'array',
      title: 'Error cases',
      items: {
        type: 'object',
        additionalProperties: false,
        required: ['situation', 'expected'],
        properties: { situation: { type: 'string' }, expected: { type: 'string' } },
      },
    },
    facets: {
      type: 'object',
      additionalProperties: false,
      title: 'Facets',
      properties: {
        priority: { type: 'string', enum: ['must', 'should', 'could', "won't"], title: 'Priority' },
        effort: { type: 'string', enum: ['XS', 'S', 'M', 'L', 'XL'], title: 'Effort' },
        tags: { type: 'array', items: { type: 'string' }, title: 'Tags' },
      },
    },
  },
};

const template: TemplateView = {
  typeId: 'requirements.functional',
  schemaVersion: '1.1',
  name: 'Functional requirement',
  category: 'Requirements',
  keyPrefix: 'REQ',
  useFor: 'One observable behaviour of the product, with the criteria that prove it works.',
  notFor: 'How fast or reliable something must be.',
  fields: [
    { name: 'description', label: 'Description', help: 'What the product does, in the user\'s words.', input: 'longText', required: true, example: 'A customer can order a custom cake.' },
    {
      name: 'acceptanceCriteria',
      label: 'Acceptance criteria',
      help: 'Testable statements.',
      input: 'table',
      required: true,
      example: [{ id: 'AC-1', statement: 'Given a date, when I order, then I get a confirmation.' }],
      columns: [
        { name: 'id', label: 'Id', help: 'A short id such as AC-1.', input: 'text', required: true },
        { name: 'statement', label: 'Criterion', help: 'One testable statement.', input: 'longText', required: true },
      ],
    },
    {
      name: 'errorCases',
      label: 'Error cases',
      help: 'What happens when things go wrong.',
      input: 'table',
      required: false,
      columns: [
        { name: 'situation', label: 'Situation', help: 'What goes wrong.', input: 'text', required: true },
        { name: 'expected', label: 'Expected behaviour', help: 'What the product does then.', input: 'longText', required: true },
      ],
    },
    { name: 'priority', label: 'Priority (older form)', help: 'Prefer Facets, Priority.', input: 'text', required: false },
    { name: 'rationale', label: 'Rationale', help: 'Why it is needed.', input: 'longText', required: false },
    { name: 'source', label: 'Source', help: 'Where it came from.', input: 'text', required: false },
  ],
  facets,
  checklist: ['Describes one behaviour.', 'Error cases are covered.'],
  typicalRelations: [
    { code: 'satisfies', direction: 'incoming', with: 'component, interface', why: 'The design elements that meet it.' },
    { code: 'derived_from', direction: 'outgoing', with: 'goal', why: 'Where it comes from.' },
  ],
  readyToDecide: ['Description.', 'At least one testable acceptance criterion.'],
  readyToBuild: ['Validated by a test case.'],
  example: { description: 'A customer can order a custom cake.', acceptanceCriteria: [{ id: 'AC-1', statement: 'Given a date, when I order, then I get a confirmation.' }] },
};

function names(form: FormField | null) {
  return (form?.fields ?? []).map((field) => field.name);
}

function field(form: FormField | null, name: string): FormField {
  const found = form?.fields?.find((entry) => entry.name === name);
  if (!found) throw new Error(`no field ${name}`);
  return found;
}

describe('building a form from a schema', () => {
  it('shows a 1.0 item only the fields its own version accepts, labelled by the template', () => {
    const form = buildForm(functional10, template);

    expect(names(form)).toEqual(['description', 'acceptanceCriteria', 'priority', 'rationale', 'source']);
    expect(field(form, 'description')).toMatchObject({ kind: 'longText', required: true, label: 'Description' });
    expect(field(form, 'description').help).toContain("in the user's words");
    const criteria = field(form, 'acceptanceCriteria');
    expect(criteria).toMatchObject({ kind: 'table', required: true, minItems: 1 });
    expect(criteria.fields?.map((column) => [column.name, column.kind, column.label])).toEqual([
      ['id', 'text', 'Id'],
      ['statement', 'longText', 'Criterion'],
    ]);
    expect(field(form, 'priority').label).toBe('Priority (older form)');
  });

  it('gives a 1.1 item its new fields, with the shared facets last as choices', () => {
    const form = buildForm(functional11, template);

    expect(names(form)).toEqual(['description', 'acceptanceCriteria', 'errorCases', 'priority', 'rationale', 'source', 'facets']);
    const facetsField = field(form, 'facets');
    expect(facetsField.kind).toBe('group');
    expect(facetsField.fields?.find((facet) => facet.name === 'priority')).toMatchObject({ kind: 'choice', choices: ['must', 'should', 'could', "won't"] });
    expect(facetsField.fields?.find((facet) => facet.name === 'tags')?.kind).toBe('list');
  });

  it('handles the other shapes the platform stores without falling back to JSON for the whole item', () => {
    const specDecision = buildForm(
      {
        type: 'object',
        required: ['topic', 'scope', 'decision'],
        properties: {
          scope: { type: 'object', required: ['level'], properties: { level: { enum: ['platform', 'tenant', 'project'] }, applies: { type: 'array', items: { type: 'string', maxLength: 200 } } } },
          topic: { type: 'string', maxLength: 120, minLength: 1 },
          locked: { type: 'boolean' },
          decision: { type: 'object', required: ['choice'], properties: { choice: { type: 'string' }, params: { type: 'object', additionalProperties: { type: ['string', 'integer', 'boolean'] } } } },
          constraints: { type: 'array', items: { type: 'object', properties: { rule: { type: 'string' }, value: { type: ['string', 'integer', 'boolean'] } } } },
        },
      },
      null,
    );

    const scope = field(specDecision, 'scope');
    expect(scope.fields?.map((member) => [member.name, member.kind])).toEqual([
      ['level', 'choice'],
      ['applies', 'list'],
    ]);
    expect(field(specDecision, 'topic').kind).toBe('text');
    expect(field(specDecision, 'locked').kind).toBe('boolean');
    expect(field(specDecision, 'decision').fields?.find((member) => member.name === 'params')?.kind).toBe('map');
    expect(field(specDecision, 'constraints').fields?.find((member) => member.name === 'value')).toMatchObject({ kind: 'text', numeric: true });

    expect(buildForm({ type: 'object' }, null)?.kind).toBe('map');
    expect(field(buildForm({ type: 'object', properties: { odd: { oneOf: [{ type: 'string' }] } } }, null), 'odd').kind).toBe('json');
  });
});

describe('content the form produces', () => {
  it('starts a new item from its required fields, numbering the first criterion', () => {
    expect(initialContent(buildForm(functional10, template)!)).toEqual({
      description: '',
      acceptanceCriteria: [{ id: 'AC-1', statement: '' }],
    });
  });

  it('continues the numbering when a row is added', () => {
    const criteria = field(buildForm(functional10, template), 'acceptanceCriteria');
    expect(blankRow(criteria, [{ id: 'AC-1' }, { id: 'AC-2' }])).toEqual({ id: 'AC-3', statement: '' });
  });

  it('drops optional fields left empty but keeps required ones and fields it does not know', () => {
    const form = buildForm(functional11, template)!;
    const saved = prune(
      { description: '', acceptanceCriteria: [{ id: 'AC-1', statement: 'x' }], rationale: '  ', errorCases: [], facets: { priority: '', tags: [''] }, legacy: 'kept' },
      form,
    );
    expect(saved).toEqual({ description: '', acceptanceCriteria: [{ id: 'AC-1', statement: 'x' }], legacy: 'kept' });
  });

  it('names the required fields still empty, nested ones with their row', () => {
    const form = buildForm(functional10, template)!;
    expect(missingRequired({ description: '', acceptanceCriteria: [{ id: 'AC-1', statement: '' }] }, form)).toEqual([
      'Description',
      'Acceptance criterion 1 › Criterion',
    ]);
  });
});

function mockCatalogue(schemaDocument: unknown) {
  apiFetch.mockImplementation((path: string) => {
    if (path === '/schemas') {
      return Promise.resolve([
        { namespace: 'requirements.functional', version: '1.0', status: 'Published', document: JSON.stringify(schemaDocument) },
      ]);
    }
    if (path === '/schemas/templates') return Promise.resolve([template]);
    if (path === '/relation-types') {
      return Promise.resolve([
        { code: 'satisfies', name: 'Satisfies', phrase: 'satisfies', inversePhrase: 'is satisfied by' },
        { code: 'derived_from', name: 'Derived from', phrase: 'is derived from', inversePhrase: 'is the source of' },
      ]);
    }
    return Promise.resolve([]);
  });
}

function Harness({ start, onSaved }: { start: string; onSaved: (value: string) => void }) {
  const [value, setValue] = useState(start);
  return (
    <ContentEditor
      typeId="requirements.functional"
      schemaVersion="1.0"
      value={value}
      onChange={(next) => {
        setValue(next);
        onSaved(next);
      }}
    />
  );
}

describe('the guided editor', () => {
  beforeEach(() => resetCatalogueCache());
  afterEach(() => {
    cleanup();
    apiFetch.mockReset();
  });

  it('fills a new item from its template and saves what the person types', async () => {
    mockCatalogue(functional10);
    const saved = vi.fn();
    render(<Harness start="" onSaved={saved} />);

    const description = await screen.findByLabelText(/^Description/);
    expect(JSON.parse(saved.mock.calls.at(-1)![0])).toEqual({ description: '', acceptanceCriteria: [{ id: 'AC-1', statement: '' }] });
    expect(screen.getByText(/Still to fill in: Description, Acceptance criterion 1 › Criterion/)).toBeTruthy();

    fireEvent.change(description, { target: { value: 'A customer can order a cake.' } });
    fireEvent.click(screen.getByRole('button', { name: '+ Add acceptance criterion' }));
    fireEvent.change(screen.getByLabelText(/^Criterion/, { selector: '#field-acceptanceCriteria-1-statement' }), {
      target: { value: 'Given a date, when I order, then I am told the total.' },
    });

    expect(JSON.parse(saved.mock.calls.at(-1)![0])).toEqual({
      description: 'A customer can order a cake.',
      acceptanceCriteria: [
        { id: 'AC-1', statement: '' },
        { id: 'AC-2', statement: 'Given a date, when I order, then I am told the total.' },
      ],
    });
  });

  it('shows the template guidance beside the form, with relations in plain words', async () => {
    mockCatalogue(functional10);
    render(<Harness start={JSON.stringify({ description: 'x', acceptanceCriteria: [{ id: 'AC-1', statement: 'y' }] })} onSaved={vi.fn()} />);

    expect(await screen.findByText(/This functional requirement is satisfied by component, interface/)).toBeTruthy();
    expect(screen.getByText(/This functional requirement is derived from goal/)).toBeTruthy();
    expect(screen.getByText('Ready to decide when')).toBeTruthy();
    expect(screen.getByText('Error cases are covered.')).toBeTruthy();
    // 1.0 has no error cases or facets, so the form does not offer them.
    expect(screen.queryByText('Error cases')).toBeNull();
    expect(screen.queryByText(/for weighing this item against others/)).toBeNull();
  });

  it('keeps the JSON editor one click away', async () => {
    mockCatalogue(functional10);
    render(<Harness start={JSON.stringify({ description: 'x', acceptanceCriteria: [{ id: 'AC-1', statement: 'y' }] })} onSaved={vi.fn()} />);

    await screen.findByLabelText(/^Description/);
    fireEvent.click(screen.getByRole('button', { name: 'JSON' }));
    // The stored text, exactly as saved.
    expect((screen.getByLabelText('Revision content as JSON') as HTMLTextAreaElement).value).toContain('"description":"x"');
  });
});

describe('changes made in quick succession', () => {
  afterEach(() => cleanup());

  it('keeps both when two fields change before the form redraws', () => {
    const form = buildForm(
      {
        type: 'object',
        required: ['target'],
        properties: {
          target: { type: 'object', required: ['operator'], properties: { operator: { type: 'string', enum: ['lt', 'lte'] } } },
          facets: { type: 'object', properties: { priority: { type: 'string', enum: ['must', 'should'] } } },
        },
      },
      null,
    )!;
    const saved = vi.fn();
    function Harness() {
      const [value, setValue] = useState('{"target":{}}');
      return <GuidedForm form={form} value={value} onChange={(next) => { setValue(next); saved(next); }} />;
    }
    render(<Harness />);

    act(() => {
      fireEvent.click(screen.getByRole('radio', { name: 'lte' }));
      fireEvent.click(screen.getByRole('radio', { name: 'must' }));
    });

    expect(JSON.parse(saved.mock.calls.at(-1)![0])).toEqual({ target: { operator: 'lte' }, facets: { priority: 'must' } });
  });
});

describe('connected items', () => {
  beforeEach(() => resetCatalogueCache());
  afterEach(() => {
    cleanup();
    apiFetch.mockReset();
  });

  it('reads a relationship from the item being looked at, using the inverse wording', async () => {
    mockCatalogue(functional10);
    workspace.value = {
      knowledge: [
        { id: 'req-1', key: 'REQ-1', title: 'Order a cake' },
        { id: 'cmp-1', key: 'CMP-1', title: 'Order service' },
      ],
      outline: { nodes: [], proposals: [], links: [] },
      relationships: [{ id: 'rel-1', sourceItemId: 'cmp-1', targetItemId: 'req-1', relationTypeCode: 'satisfies', status: 'Active' }],
      workItems: [],
    };

    render(
      <MemoryRouter>
        <KnowledgeContext item={{ id: 'req-1', key: 'REQ-1', title: 'Order a cake' } as never} />
      </MemoryRouter>,
    );

    await waitFor(() => expect(screen.getByText(/This is satisfied by/)).toBeTruthy());
    expect(screen.getByRole('link', { name: 'CMP-1 · Order service' })).toBeTruthy();
  });
});
