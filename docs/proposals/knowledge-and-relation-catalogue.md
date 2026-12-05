# Proposal: the design catalogue — knowledge types, relations and templates

Status: proposal, decisions needed (section 10) · Date: 2026-12-06

## 1. Summary

Everything DevWeave knows about an application is a Knowledge item of some type, joined to other items by relations.
That vocabulary is the language people, designing agents and the DevWeave assistant use to describe a product, so it
decides how good every design in DevWeave can be.

Today the vocabulary is thin. There are 18 types and 11 relations, the types are mostly bare field names, and only
the functional requirement has a proper form in Studio; every other type is edited as raw JSON. Nothing tells a person
or an agent when to use a type, what a good one looks like, or which relations it should have.

This proposal:

1. Surveys the types and relations that established practice uses to design software (section 3).
2. Organises them into **8 categories and 29 knowledge types**: 18 core types every application needs, and 11
   extended ones (section 4).
3. Defines **21 core relations** (9 existing, 12 new) and 2 extended ones, each with a meaning, an inverse label
   and endpoint rules (section 6).
4. Defines one **template format** per type that both audiences read from the same source: Studio builds a guided
   form from it, and agents and the assistant receive it through MCP (sections 5 and 7).

Existing items stay valid: current types are enriched with optional fields only, and existing relations keep working.

## 2. Where DevWeave is today

| Finding | Effect |
| --- | --- |
| 18 types: 15 stored as Knowledge items, 3 mapped onto work, activity and evidence records | Reasonable coverage of requirements, architecture and delivery |
| No type for personas, the business domain (terms, entities, rules), screens, test cases, or open questions | Agents put these in notes, free text or the wrong type, so they cannot be traced or checked |
| Schemas are field names without descriptions, examples or guidance | An agent guesses what `scope` or `status` should contain; a person sees an empty JSON editor |
| Only the functional requirement has a form in Studio | Reviewers and editors read and write JSON for every other type |
| 11 relations; only `satisfies`, `implements` and `validates` restrict their endpoints | Agents pick relations loosely, and the graph cannot answer "what is affected if this changes?" reliably |
| `satisfies` and `implements` overlap; `approved_by` and `generated_by` record provenance DevWeave already tracks | The same meaning is expressed two ways, and design links mix with bookkeeping |
| No inverse labels ("is satisfied by") and no descriptions on relations | The "Connected to" panel cannot read naturally from both ends |
| The `validates` rule names a type `plan.test` that does not exist | Test-like items have no valid way to validate anything |

## 3. What established practice uses

The catalogue below is assembled from the vocabularies teams already use. Each source contributes the parts it is
strongest at.

| Source | What it contributes |
| --- | --- |
| Requirements engineering (ISO/IEC/IEEE 29148, Volere) | Functional and non-functional requirements, constraints, rationale, source, priority |
| ISO/IEC 25010:2023 | The quality characteristics a non-functional requirement belongs to: functional suitability, performance efficiency, compatibility, interaction capability, reliability, security, maintainability, flexibility, safety |
| arc42 | The sections of an architecture: goals, constraints, context, building blocks, runtime, deployment, crosscutting concepts, decisions, quality, risks and technical debt, glossary |
| C4 model | People, software systems, containers and components, joined by "uses" with a technology |
| Architecture decision records (Nygard, MADR) | Context, decision drivers, options with pros and cons, outcome, consequences, status, supersession |
| Domain-driven design | Ubiquitous language (glossary), entities, invariants, domain events |
| Business analysis (BABOK) | Business rules as their own kind of knowledge |
| Use cases (Cockburn), user stories and Given/When/Then | Actor, goal, main and alternative flows; story form; testable acceptance criteria |
| UX practice | Personas, journeys, screens with their states |
| Goal modelling (KAOS, i*) | Goal refinement, contribution to goals, obstacles, conflicts |
| SysML requirement relations | contain, derive, satisfy, verify, refine, trace |
| OSLC requirements and quality | satisfied by, implemented by, validated by, elaborated by |
| Risk management (ISO 31000) | Likelihood, impact, treatment (avoid, reduce, transfer, accept), owner, early warning |
| Operations practice (ITIL, SRE) | Environments, incidents, runbooks |

Two distinctions from this practice matter for the relations: **verification** asks "did we build it right?" (a test
checks a requirement) and **validation** asks "did we build the right thing?" (users confirm a goal or assumption).
And **refinement** (the same intent in more detail) is different from **derivation** (a new item deduced from
another).

## 4. The catalogue

Eight categories follow the path from why the product exists to how it is run. ★ marks the 18 core types.

| Category | Types | Answers |
| --- | --- | --- |
| **1. Strategy and scope** | ★ product vision *(new)* · ★ goal · ★ persona *(new)* · ★ assumption | Why build it, for whom, and what we are betting on |
| **2. Domain** | ★ term *(new)* · ★ entity *(new)* · ★ business rule *(new)* · domain event *(new)* | What the business world looks like, in its own words |
| **3. Requirements** | ★ functional requirement · ★ quality requirement · ★ constraint · use case *(new)* | What the product must do and how well |
| **4. Experience** | ★ screen *(new)* · journey *(new)* · feedback | How people use it |
| **5. Architecture** | ★ external system *(new)* · ★ component · ★ interface · ★ decision · technical specification | How it is built and why that way |
| **6. Quality and risk** | ★ test case *(new)* · ★ risk · ★ open question *(new)* | How we know it works, what could go wrong, what is undecided |
| **7. Delivery and operations** | release · environment *(new)* · deployment · runbook *(new)* · incident | How it ships and runs |
| **8. Learning** | lesson | What we learned |

Work items, activity reports and test results stay as they are: records with their own pages, not Knowledge
templates.

## 5. Templates by type

Each template has a key prefix (suggested, not enforced), required fields (marked *), optional fields, and a one-line
"use it for". Fields in a list are written `field[]`. "Enriched" means an existing type gains optional fields only.

### 5.1 Strategy and scope

| Type (id) | Use it for | Prefix | Fields |
| --- | --- | --- | --- |
| ★ Product vision (`strategy.vision`, new) | The one-page statement of the product; one per application | VIS | problem*, targetUsers*, valueProposition*, inScope[], outOfScope[], successMeasures[], alternatives[] |
| ★ Goal (`strategy.goal`, enriched) | An outcome the product must achieve | GOAL | statement*, rationale, successMeasures[] (measure, baseline, target, by), priority, owner, targetDate |
| ★ Persona (`strategy.persona`, new) | A kind of user or stakeholder the design serves | PER | name*, role*, goals[]*, painPoints[], context, skillsAndAccessibility, quote |
| ★ Assumption (`strategy.assumption`, enriched) | Something believed true but not yet proven | ASM | statement*, source, confidence (low, medium, high), howToValidate, validationOwner, dueDate, status (unvalidated, confirmed, refuted) |

### 5.2 Domain

| Type (id) | Use it for | Prefix | Fields |
| --- | --- | --- | --- |
| ★ Term (`domain.term`, new) | A word with a precise meaning in this business | TERM | term*, definition*, synonyms[], examples[], notToBeConfusedWith[] |
| ★ Entity (`domain.entity`, new) | A thing the system keeps data about | ENT | name*, description*, attributes[]* (name, type, required, description), identifier, lifecycleStates[], invariants[], associations[] (entity, multiplicity, description) |
| ★ Business rule (`domain.business-rule`, new) | A policy or calculation the business imposes, independent of screens and code | RULE | statement*, kind (validation, calculation, policy, authorisation), rationale, examples[] (given, then), exceptions[], source |
| Domain event (`domain.event`, new) | Something that happened that others react to, named in the past tense | EVT | name*, meaning*, trigger, payload[], producers, consumers |

### 5.3 Requirements

| Type (id) | Use it for | Prefix | Fields |
| --- | --- | --- | --- |
| ★ Functional requirement (`requirements.functional`, enriched) | One observable behaviour | REQ | description*, acceptanceCriteria[]* (id, statement, optional given/when/then), story (asA, iWant, soThat), priority (must, should, could, won't), rationale, source |
| ★ Quality requirement (`requirements.nonfunctional`, enriched) | A measurable quality, such as response time or availability | NFR | statement*, qualityAttribute* (the nine ISO 25010 characteristics), metric*, target*, condition*, verificationMethod*, evidencePolicy, owner, rationale, source |
| ★ Constraint (`requirements.constraint`, enriched) | A limit the design must respect: law, budget, platform, deadline | CON | constraintType* (technical, legal, regulatory, business, organisational, schedule, budget), statement*, rationale, scope, source |
| Use case (`requirements.use-case`, new) | A goal an actor reaches through several steps | UC | actor*, goal*, trigger, preconditions[], mainFlow[]*, alternativeFlows[] (at step, condition, steps), postconditions[] |

### 5.4 Experience

| Type (id) | Use it for | Prefix | Fields |
| --- | --- | --- | --- |
| ★ Screen (`experience.screen`, new) | A page or view and what it lets the user do | SCR | purpose*, primaryUser, keyContent[]*, actions[]* (label, result), states[] (empty, loading, error, success), navigation (from, to), accessibilityNotes |
| Journey (`experience.journey`, new) | A persona's path to a goal across steps and channels | JRN | persona*, goal*, stages[]* (stage, action, touchpoint, painPoint, opportunity), outcome |
| Feedback (`experience.feedback`) | What a user or stakeholder said | FB | unchanged |

### 5.5 Architecture

| Type (id) | Use it for | Prefix | Fields |
| --- | --- | --- | --- |
| ★ External system (`architecture.external-system`, new) | A system outside the product that it depends on: payments, email, maps | EXT | name*, purpose*, provider, interfaceSummary, reliabilityExpectations, costNotes |
| ★ Component (`architecture.component`, enriched) | A part of the product that runs or is deployed: web app, service, database, queue | CMP | name*, responsibility*, kind (web app, mobile app, service, function, database, queue, file store, library), technology, scalingNotes, interfaces[], dependencies[] |
| ★ Interface (`architecture.interface`, enriched) | A contract between components or systems | API | protocol*, operations[] (name, input, output, errors), authentication, schemaReference, version, owner |
| ★ Decision (`architecture.decision`, enriched) | A significant choice and why | ADR | context*, decision*, status (proposed, accepted, deprecated, superseded), decisionDrivers[], alternatives[] (option, pros[], cons[]), consequences[], confirmation |
| Technical specification (`specification.technical`, enriched) | Detailed rules a part must follow, including crosscutting concerns such as security, logging, error handling and data retention | SPEC | purpose*, normativeContent*, concern, scope, references[] |

### 5.6 Quality and risk

| Type (id) | Use it for | Prefix | Fields |
| --- | --- | --- | --- |
| ★ Test case (`verification.test-case`, new) | A planned check that something works | TC | objective*, level* (unit, integration, end-to-end, manual, performance, security, accessibility), steps[]* (action, expected), preconditions[], testData, automated |
| ★ Risk (`governance.risk`, enriched) | Something uncertain that would hurt if it happened | RISK | description*, cause, likelihood (low, medium, high), impact (low, medium, high), response (avoid, reduce, transfer, accept), mitigation, earlyWarning, owner, status |
| ★ Open question (`governance.open-question`, new) | Something that must be decided but is not yet | Q | question*, whyItMatters*, options[], owner, neededBy, status (open, answered, deferred) |

### 5.7 Delivery and operations

| Type (id) | Use it for | Prefix | Fields |
| --- | --- | --- | --- |
| Release (`delivery.release`) | A version that ships a set of changes | REL | unchanged |
| Environment (`delivery.environment`, new) | A place the product runs: development, staging, production | ENV | name*, purpose*, hosting, url, dataPolicy (real, masked, synthetic), accessNotes |
| Deployment (`delivery.deployment`) | A record that a release reached an environment | DEP | unchanged |
| Runbook (`operation.runbook`, new) | What to do when a known situation happens | RUN | situation*, steps[]*, verification, rollback, escalation |
| Incident (`operation.incident`) | Something that went wrong in operation | INC | unchanged |

### 5.8 Learning

| Type (id) | Use it for | Prefix | Fields |
| --- | --- | --- | --- |
| Lesson (`learning.lesson`) | What we learned and why it matters | LES | unchanged |

## 6. Relations

Every relation reads naturally from both ends ("REQ-ORDER **is verified by** TC-ORDER-1"). "Any" means any Knowledge
type. Symmetric relations read the same both ways.

### 6.1 Why it exists (motivation and traceability)

| Code | Reads | Inverse | Meaning | From → to |
| --- | --- | --- | --- | --- |
| `contributes_to` *(new)* | contributes to | is advanced by | Advances a goal or one of its success measures | requirement, use case, screen, component, decision → goal, vision |
| `serves` *(new)* | serves | is served by | Exists for this kind of user | goal, requirement, use case, journey, screen → persona |
| `derived_from` | is derived from | gives rise to | A new item deduced from another (a constraint from a law, a quality requirement from a risk) | any → any |
| `refines` *(new)* | refines | is refined by | The same intent in more detail (a sub-goal, a use case broken into requirements) | same category → same category |
| `based_on` *(new)* | is based on | underpins | Relies on an assumption; if it is refuted, this needs review | any → assumption |

### 6.2 How it is built (design and structure)

| Code | Reads | Inverse | Meaning | From → to |
| --- | --- | --- | --- | --- |
| `satisfies` | satisfies | is satisfied by | A design element meets a requirement | component, interface, decision, specification, screen → functional, quality, constraint, business rule, use case |
| `implements` | implements | is implemented by | A component realises a contract or specification | component → interface, specification |
| `exposes` *(new)* | exposes | is exposed by | A component offers an interface | component → interface |
| `uses` *(new)* | uses | is used by | Talks to at run time; put the protocol in the reason | component → component, interface, external system |
| `manages` *(new)* | manages | is managed by | Is the source of truth for this data | component → entity |
| `contains` | contains | is part of | Structural composition (a system and its components, an entity and its parts) | component → component; entity → entity |
| `associates_with` *(new, symmetric)* | is associated with | is associated with | Two entities are related; multiplicity lives on the entity | entity ↔ entity |
| `depends_on` | depends on | is needed by | Cannot be done, or is not valid, without the other | any → any |

### 6.3 How we know (verification and validation)

| Code | Reads | Inverse | Meaning | From → to |
| --- | --- | --- | --- | --- |
| `verifies` *(new)* | verifies | is verified by | A test checks that this is met | test case → functional, quality, constraint, business rule, interface, use case |
| `validates` | validates | is validated by | Evidence from people confirms (or refutes) that this is right | feedback, lesson → goal, assumption, requirement, journey, persona |

### 6.4 What could go wrong, and what is settled

| Code | Reads | Inverse | Meaning | From → to |
| --- | --- | --- | --- | --- |
| `threatens` *(new)* | threatens | is threatened by | A risk endangers this | risk → goal, requirement, component, release |
| `mitigates` *(new)* | mitigates | is mitigated by | Reduces a risk's likelihood or impact | decision, requirement, component, test case, runbook → risk |
| `resolves` *(new)* | resolves | is resolved by | Settles an open question | decision → open question |
| `conflicts_with` *(symmetric)* | conflicts with | conflicts with | Both cannot hold; needs a decision | any ↔ any |
| `supersedes` | supersedes | is superseded by | Replaces an earlier item of the same type | decision, specification, release → the same type |
| `references` | references | is referenced by | Related, when no other relation fits. Use sparingly | any → any |

### 6.5 Extended

| Code | Reads | Inverse | Meaning | From → to |
| --- | --- | --- | --- | --- |
| `emits` *(new)* | emits | is emitted by | Produces a domain event | component, use case → domain event |
| `reacts_to` *(new)* | reacts to | triggers | Does something when the event happens | component, business rule → domain event |

### 6.6 Retired from the design vocabulary

`approved_by` and `generated_by` record provenance, which DevWeave already keeps on every revision and review. They
stay valid for existing edges but are no longer offered to agents or in Studio.

### 6.7 Which relation to use

| If you mean | Use |
| --- | --- |
| "This is a more detailed version of that" | `refines` |
| "This came out of that, but is a different thing" | `derived_from` |
| "This design meets that requirement" | `satisfies` |
| "This component fulfils that contract" | `implements` |
| "This calls that at run time" | `uses` |
| "This cannot happen until that is done" | `depends_on` |
| "A test proves this" | `verifies` (test → item) |
| "Users confirmed this is right" | `validates` |
| "Where this sits in the plan" | the plan outline, not a relation |

## 7. The template format

Every type has one template, owned by the platform and versioned. It contains:

| Part | Example: functional requirement |
| --- | --- |
| Name, category, prefix | "Functional requirement", Requirements, REQ |
| Use it for / not for | One observable behaviour. Not for how fast or reliable something must be: use a quality requirement |
| Fields | Each with a label, help text, an example, whether it is required, and how to enter it (text, long text, list, table, choice) |
| Quality checklist | Each criterion is observable and testable. No vague words such as "fast", "easy", "user-friendly". One behaviour per requirement. Has a priority |
| Typical relations | `contributes_to` a goal, `serves` a persona, `is satisfied by` a component or screen, `is verified by` a test case, `is based on` an assumption |
| Worked example | A complete, filled-in requirement |
| Version | 1.1 (adds the optional story and Given/When/Then fields to 1.0) |

**One source, three readers.**

```mermaid
flowchart LR
    T[Type template<br/>schema with labels, help and examples<br/>+ purpose, checklist, relations, example]
    T --> S[Studio<br/>guided form, help beside each field,<br/>checklist while editing]
    T --> A[Agents over MCP<br/>list_schemas, get_template]
    T --> D[DevWeave assistant<br/>planning chat, Check mode]
    T --> V[Validation<br/>same JSON Schema on save]
```

- **The schema** uses only standard JSON Schema keywords. Labels, help text and examples are the standard `title`,
  `description` and `examples` keywords, so validation is unchanged and any agent that reads JSON Schema understands
  them.
- **The guidance** (use it for, not for, checklist, typical relations, worked example, input hints) sits beside the
  schema in the type definition, not inside it, so it can never affect validation.
- **Studio** builds a form from the template for every type, with help text beside each field and the checklist
  shown while editing. The JSON editor stays available for experts.
- **Agents** get the catalogue summary from `list_schemas` (each type's name, category and "use it for", so they can
  pick the right type) and the full template from a new `get_template` tool. `list_relation_types` returns each
  relation's meaning, inverse label and endpoints.
- **The DevWeave assistant** uses the same templates to build items in the planning chat and to check items against
  the checklist.

How the functional requirement form would look:

```
┌ Functional requirement ──────────────────────────────────────────────┐
│ One observable behaviour. For how fast or reliable, use a quality    │
│ requirement.                                                         │
│                                                                      │
│ Description *                                                        │
│ ┌──────────────────────────────────────────────────────────────────┐ │
│ │ A customer can order a custom cake for a chosen date.            │ │
│ └──────────────────────────────────────────────────────────────────┘ │
│ What the system does, in the user's words.                           │
│                                                                      │
│ As a / I want / so that (optional)                                   │
│                                                                      │
│ Acceptance criteria *                                    [+ Add]     │
│  AC-1  Given an available date, when I order, I get a confirmation   │
│  AC-2  Dates less than two days away cannot be chosen                │
│                                                                      │
│ Priority   ( Must ) ( Should ) ( Could ) ( Won't )                   │
│                                                                      │
│ Checklist  ✓ testable criteria   ✓ one behaviour   ! no priority yet │
└──────────────────────────────────────────────────────────────────────┘
```

## 8. Compatibility

- **Existing items stay valid.** Enriched types are published as version 1.1 with optional fields only; items saved
  against 1.0 keep validating against 1.0, and their next revision may use 1.1.
- **New types** are published as version 1.0 alongside the existing ones.
- **Relations.** New relation types are added. Tightened endpoint rules (for example `implements` becoming
  component → interface or specification) apply to new edges only; existing edges remain and are listed so they can
  be reviewed.
- **The `plan.test` rule** is replaced by the new test case type.
- **Tenant extensions** (a tenant adding its own types or fields) are left for later, the way the specification
  catalogue already supports overlays.

## 9. Delivery plan

| Phase | Delivers | Done when |
| --- | --- | --- |
| 1. Template format | The template structure; labels, help and examples on the 15 existing schemas (1.1); `get_template`; richer `list_schemas` and `list_relation_types` | An agent can choose a type and fill it correctly from the template alone |
| 2. Studio forms | A form generated from any template, with help and checklist; inverse labels in "Connected to" | No type needs the JSON editor for ordinary editing |
| 3. Core additions | The 9 new core types and the new relations with their endpoint rules | A planning chat can describe a whole application in the catalogue |
| 4. Extended additions | The 5 new extended types and the extended relations | — |
| 5. Use the graph | Impact views built on the relations: a refuted assumption flags everything based on it; a changed requirement lists what satisfies and verifies it | A change shows its consequences before anyone approves it |

## 10. Decisions needed

| # | Question | Recommendation |
| --- | --- | --- |
| 1 | Adopt the 8 categories, with 18 core and 11 extended types? | Yes |
| 2 | Enrich existing types in place (version 1.1, optional fields only) rather than replace them? | Yes, so no existing item breaks |
| 3 | Adopt the 21 core relations (and the 2 extended ones) with inverse labels and endpoint rules? | Yes |
| 4 | Narrow `implements` to component → interface or specification, and use `satisfies` for design → requirement? | Yes, for new edges; existing edges kept |
| 5 | Retire `approved_by` and `generated_by` from the design vocabulary? | Yes; provenance is already recorded |
| 6 | Platform-owned templates only for now, tenant extensions later? | Yes |
