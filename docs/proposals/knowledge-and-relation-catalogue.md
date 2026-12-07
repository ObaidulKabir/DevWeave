# Proposal: the design catalogue — knowledge types, relations and templates

Status: accepted 2026-12-06 (section 14), being delivered in phases (section 13) · Last updated: 2026-12-07

## 1. Summary

Knowledge items and the relations between them are the basic elements of every design in DevWeave. People decide by
reading them, agents build from them, and the DevWeave assistant writes them. The catalogue of types and relations
therefore has to pass two tests, for any kind of software:

- **Enough to decide:** a person can approve, reject or choose between options from what is recorded, without asking
  the author what they meant.
- **Enough to build:** an agent can implement a piece of work from the recorded items and their relations alone,
  without inventing data shapes, contracts, behaviour or rules.

Today's catalogue (18 types, 11 relations, mostly bare field names) passes neither, and it is shaped around web
applications. This proposal replaces it with a model in three layers, plus relations and readiness rules:

1. **Common facets** on every item: priority, value, effort, confidence, owner and more, so any item can be weighed.
2. **37 universal types** in 10 categories, 22 of them core, that every kind of software uses.
3. **9 domain packs** with 40 specialised types for mobile, data and analytics, AI and ML, embedded and IoT, security
   and compliance, infrastructure, integration, games, and commerce. A project turns on only the packs it needs.
4. **33 relations** in 10 groups, each with a meaning, an inverse label, endpoint rules and its own attributes (the
   protocol of a `uses`, the operations of a `writes`).
5. **Readiness rules** in every template: what makes an item ready to decide and ready to build, checked over its
   fields and its relations.
6. **Two views** built on all of this: the decision view a person sees before approving, and the implementation
   bundle an agent receives with a piece of work.

One template per type carries all of it, and Studio, agents and the assistant read the same template. Existing items
stay valid.

## 2. The two tests

| A person deciding needs | Provided by |
| --- | --- |
| What it is and why it exists | The item's content; `contributes_to` a goal, `serves` a persona, `derived_from` its source |
| How much it matters, costs and is believed | Facets: priority, value, effort, confidence |
| What the choices were, and against which criteria | Decision: criteria, options with pros and cons, chosen option, reversibility |
| What could go wrong | Risks that `threaten` it, and what `mitigates` them |
| What it changes or breaks | The impact view: everything that depends on, satisfies, is based on or is governed by it |
| What is still undecided | Open questions linked to it, and its readiness gaps |
| Whether it is ready to approve | "Ready to decide" rules |

| An agent implementing needs | Provided by |
| --- | --- |
| The behaviour to build and how to know it is done | Functional requirement with acceptance criteria and error cases; `verifies` test cases |
| The data, exactly | Entity attributes with types and rules; data store schema; code lists; `reads` / `writes` with operations |
| The contracts | Interface operations with inputs, outputs, errors, authentication, versioning |
| The behaviour over time | State machines and flows (runtime sequences, processes, scheduled jobs) |
| Who may do what | Roles and their `grants` |
| The rules it must follow | Business rules; constraints, decisions and specifications that `govern` it; the bound technology stack |
| Where it runs and how it is configured | `runs_on` deployment nodes and environments; configuration items |
| The quality it must reach | Quality requirements with measurable targets and scenarios |
| Whether it may start | "Ready to build" rules |

## 3. Where DevWeave is today

| Finding | Effect |
| --- | --- |
| 18 types: 15 stored as Knowledge items, 3 mapped onto work, activity and evidence records | Requirements, architecture and delivery are covered; most else is not |
| No common facts for weighing items (priority, value, effort, confidence) | Owners compare items they cannot rank |
| No behaviour types (state machines, flows, jobs), physical data stores, roles, configuration | Agents invent lifecycles, schemas, permissions and settings |
| No types for mobile, data, AI, embedded, security, infrastructure or integration work | Those projects record their design in notes, or not at all |
| Schemas are field names without descriptions, examples or guidance | An agent guesses what `scope` or `status` should contain |
| Only the functional requirement has a form in Studio | Every other type is edited as raw JSON |
| Relations have no attributes, descriptions or inverse labels; only 3 restrict their endpoints | "Uses" cannot say how, "depends on" cannot say how strongly, and the graph cannot answer "what is affected?" reliably |
| `satisfies` and `implements` overlap; `approved_by` and `generated_by` duplicate provenance DevWeave already keeps | Two ways to say one thing, and bookkeeping mixed into design |
| The `validates` rule names a type `plan.test` that does not exist | Tests have no valid way to be linked |

## 4. What established practice uses

| Source | What it contributes |
| --- | --- |
| Requirements engineering (ISO/IEC/IEEE 29148, Volere) | Functional and quality requirements, constraints, rationale, source, priority |
| ISO/IEC 25010:2023 | Quality characteristics: functional suitability, performance efficiency, compatibility, interaction capability, reliability, security, maintainability, flexibility, safety |
| Quality attribute scenarios (ATAM) | Source, stimulus, environment, response, response measure |
| arc42 and ISO/IEC/IEEE 42010 | Goals, constraints, context, building blocks, runtime, deployment, crosscutting concepts, decisions, risks, glossary |
| C4 model | People, systems, containers, components, deployment nodes; "uses" with a technology |
| Decision records (Nygard, MADR) | Context, drivers, options with pros and cons, outcome, consequences, status, supersession |
| Domain-driven design | Ubiquitous language, entities, invariants, domain events |
| Business analysis (BABOK) | Business rules as their own kind of knowledge |
| Use cases, user stories, Given/When/Then | Actors, goals, flows, story form, testable criteria |
| UML and BPMN | State machines, sequences, business processes |
| UX practice | Personas, journeys, screens and their states, content |
| Goal modelling (KAOS, i*) | Goal refinement, contribution, obstacles, conflicts |
| SysML and OSLC | contain, derive, satisfy, verify, refine, trace; satisfied, implemented, validated by |
| Risk (ISO 31000), threat modelling (STRIDE) | Likelihood, impact, treatment; assets, threats, controls |
| Access control (RBAC, ABAC) | Roles, permissions on resources and actions, conditions |
| Data practice (lineage, data contracts) | Sources, datasets, pipelines, quality rules, metric definitions |
| ML practice (model cards, evaluations) | Model purpose, inputs, limits; evaluation datasets, metrics and thresholds; guardrails |
| Functional safety (ISO 26262, IEC 61508) | Hazards, safety goals, integrity levels |
| Operations (ITIL, SRE) | Environments, configuration, service level objectives, alerts, runbooks, incidents, recovery |

## 5. The model

```mermaid
flowchart TB
    F[Common facets<br/>on every item] --> U[Universal types<br/>37, in 10 categories]
    U --> P[Domain packs<br/>turned on per project]
    U --- R[Relations<br/>33, with attributes]
    P --- R
    U --> T[One template per type<br/>fields, guidance, readiness rules]
    P --> T
    T --> V1[Decision view<br/>for people]
    T --> V2[Implementation bundle<br/>for agents]
```

- **Facets** are the same on every item, so anything can be ranked, filtered and rolled up.
- **Universal types** are domain-neutral. A component can be a web service, firmware or a mobile app; an interface
  can be REST, a message topic, an SDK call, a command line or an I²C bus. A `kind` field keeps them precise without
  multiplying types.
- **Domain packs** add the concepts a general type cannot carry well (a dataset's lineage, a model's evaluation, a
  hazard's integrity level). A project turns a pack on in its settings, the same way the specification catalogue
  already offers packs.
- **Relations** connect items across all layers and carry their own attributes.
- **Readiness rules** turn the graph into a checklist for approving and for building.

## 6. Common facets

Every item, whatever its type, may carry these. Lifecycle, review, verification and currency states already exist on
every item and are not repeated.

| Facet | Values | Used for |
| --- | --- | --- |
| priority | must, should, could, won't | Scope decisions; what is built first |
| value | low, medium, high | Weighing against effort |
| effort | XS, S, M, L, XL | Sizing; rolls up across a plan |
| confidence | low, medium, high | How sure the author is; low confidence invites a question or a spike |
| owner | free text (a person, role or team) | Who answers for it |
| dueBy | date | When it is needed |
| tags | list | Filtering |

## 7. Universal types

★ marks the 22 core types. Domain event, deployment node and environment are delivered with them in phase 3, because
`emits`, `reacts_to` and `runs_on` have nothing to connect to without them. Each row gives the type id, what to use it for, a suggested key prefix, and its fields
(required fields marked *, lists written `field[]`). "Enriched" means an existing type gains optional fields only;
"new" types do not exist today.

### 7.1 Strategy and scope

| Type | Use it for | Prefix | Fields |
| --- | --- | --- | --- |
| ★ Product vision `strategy.vision` (new) | The one-page statement of the product; one per application | VIS | problem*, targetUsers*, valueProposition*, inScope[], outOfScope[], successMeasures[], alternatives[] |
| ★ Goal `strategy.goal` (enriched) | An outcome the product must achieve | GOAL | statement*, rationale, successMeasures[] (measure, baseline, target, by) |
| ★ Persona `strategy.persona` (new) | A kind of person the design serves | PER | name*, role*, goals[]*, painPoints[], context, skillsAndAccessibility, quote |
| ★ Assumption `strategy.assumption` (enriched) | Something believed true, not yet proven | ASM | statement*, source, howToValidate, status (unvalidated, confirmed, refuted) |

### 7.2 Decisions

| Type | Use it for | Prefix | Fields |
| --- | --- | --- | --- |
| ★ Decision `architecture.decision` (enriched) | A significant choice and why | ADR | context*, decision*, status (proposed, accepted, deprecated, superseded), criteria[] (name, weight), options[] (option, pros[], cons[], score), chosenOption, consequences[], reversibility (easy, costly, one-way), reviewBy, confirmation |
| ★ Open question `governance.open-question` (new) | Something that must be decided but is not yet | OQ | question*, whyItMatters*, options[], blocking (yes, no), status (open, answered, deferred), answer |

### 7.3 Domain

| Type | Use it for | Prefix | Fields |
| --- | --- | --- | --- |
| ★ Term `domain.term` (new) | A word with a precise meaning in this business | TERM | term*, definition*, synonyms[], examples[], notToBeConfusedWith[] |
| ★ Entity `domain.entity` (new) | A thing the system keeps data about | ENT | name*, description*, attributes[]* (name, type, required, unique, rules, sensitive, description), identifier, invariants[], associations[] (entity, multiplicity, description), retention |
| ★ Business rule `domain.business-rule` (new) | A policy or calculation the business imposes, independent of screens and code | RULE | statement*, kind (validation, calculation, policy, authorisation, inference), rationale, examples[]* (given, then), exceptions[], source |
| Domain event `domain.event` (new) | Something that happened that others react to, named in the past tense | EVT | name*, meaning*, payload[], trigger |
| Code list `domain.code-list` (new) | A fixed set of values: statuses, categories, countries | CL | name*, values[]* (code, label, description, active), source, changePolicy |

### 7.4 Requirements

| Type | Use it for | Prefix | Fields |
| --- | --- | --- | --- |
| ★ Functional requirement `requirements.functional` (enriched) | One observable behaviour | REQ | description*, acceptanceCriteria[]* (id, statement, or given/when/then), story (asA, iWant, soThat), errorCases[] (situation, expected behaviour), rationale, source |
| ★ Quality requirement `requirements.nonfunctional` (enriched) | A measurable quality: speed, availability, accessibility, security | NFR | statement*, qualityAttribute* (ISO 25010), metric*, target*, condition*, verificationMethod*, scenario (source, stimulus, environment, response, measure), evidencePolicy, rationale, source |
| ★ Constraint `requirements.constraint` (enriched) | A limit the design must respect | CON | constraintType* (technical, legal, regulatory, business, organisational, schedule, budget, platform), statement*, rationale, scope, source |
| Use case `requirements.use-case` (new) | A goal an actor reaches through several steps | UC | actor*, goal*, trigger, preconditions[], mainFlow[]*, alternativeFlows[] (at step, condition, steps), postconditions[] |

### 7.5 Behaviour

| Type | Use it for | Prefix | Fields |
| --- | --- | --- | --- |
| ★ State machine `behaviour.state-machine` (new) | The lifecycle of an order, a device, a document, a screen | SM | subject*, states[]* (name, meaning, initial, final), transitions[]* (from, to, event, guard, action), invariants[] |
| ★ Flow `behaviour.flow` (new) | Steps over time: a user flow, a runtime sequence between parts, a business process, a scheduled or batch job | FLOW | kind* (user flow, runtime sequence, business process, scheduled job, batch), trigger*, participants[]*, steps[]* (by, action, data, next, condition), outcomes[], errorHandling, schedule |

### 7.6 Experience

| Type | Use it for | Prefix | Fields |
| --- | --- | --- | --- |
| ★ Screen `experience.screen` (new) | A page, view or terminal screen and what it lets the user do | SCR | platform (web, iOS, Android, desktop, TV, kiosk, terminal), purpose*, keyContent[]*, actions[]* (label, result), states[] (empty, loading, error, success, offline), navigation (from, to), accessibilityNotes |
| Journey `experience.journey` (new) | A persona's path to a goal across steps and channels | JRN | persona*, goal*, stages[]* (stage, action, touchpoint, painPoint, opportunity), outcome |
| Message `experience.message` (new) | Text the product sends or shows: email, SMS, push, in-app, error message | MSG | channel*, trigger*, audience, subject, body*, variables[], tone, localisation |
| Feedback `experience.feedback` | What a user or stakeholder said | FB | unchanged |

### 7.7 Architecture and data

| Type | Use it for | Prefix | Fields |
| --- | --- | --- | --- |
| ★ External system `architecture.external-system` (new) | A system outside the product that it depends on | EXT | name*, purpose*, provider, interfaceSummary, limits (rates, quotas), reliabilityExpectations, costNotes |
| ★ Component `architecture.component` (enriched) | A part that runs or ships: app, service, function, worker, library, firmware module | CMP | name*, responsibility*, kind (web app, mobile app, desktop app, command line, library or SDK, service, function, worker, gateway, firmware), technology, statefulness, scaling |
| ★ Interface `architecture.interface` (enriched) | A contract: REST, GraphQL, gRPC, message topic, SDK, command line, file format, hardware bus | API | protocol*, operations[] (name, input, output, errors), authentication, versioning, rateLimits, idempotency, schemaReference |
| ★ Data store `architecture.data-store` (new) | Where data physically lives and its shape | DS | kind* (relational, document, key-value, search, object storage, cache, time series, file, ledger), technology, schemaOutline (tables or collections, keys, indexes), retention, backup, sizing |
| Deployment node `architecture.node` (new) | Where components run: cloud service, cluster, server, serverless, device, browser, phone | NODE | kind*, provider, region, capacity |
| Technical specification `specification.technical` (enriched) | Detailed rules for a part, including crosscutting concerns: security, logging, errors, internationalisation, data retention | SPEC | purpose*, normativeContent*, concern, scope, references[] |

### 7.8 Security and access

| Type | Use it for | Prefix | Fields |
| --- | --- | --- | --- |
| ★ Role `security.role` (new) | What a kind of user or system may do | ROLE | name*, description*, permissions[]* (resource, actions[], condition), assignment (who gets it), separationOfDuties |

### 7.9 Quality and verification

| Type | Use it for | Prefix | Fields |
| --- | --- | --- | --- |
| ★ Test case `verification.test-case` (new) | A planned check that something works | TC | objective*, level* (unit, integration, contract, end-to-end, manual, performance, security, accessibility, usability), steps[]* (action, expected), preconditions[], testData, criteriaCovered[], automated |
| ★ Risk `governance.risk` (enriched) | Something uncertain that would hurt if it happened | RISK | description*, category (product, technical, security, legal, schedule, cost, safety), cause, likelihood, impact, response (avoid, reduce, transfer, accept), mitigation, earlyWarning, status |

### 7.10 Delivery and operations

| Type | Use it for | Prefix | Fields |
| --- | --- | --- | --- |
| Environment `delivery.environment` (new) | A place the product runs: development, test, staging, production | ENV | name*, purpose*, url, dataPolicy (real, masked, synthetic), accessNotes |
| Configuration item `operation.configuration` (new) | A setting or feature flag and its values per environment | CFG | name*, purpose*, type, default, perEnvironment[], secret (the value is never stored, only where it lives), changeRisk |
| Release `delivery.release` | A version that ships a set of changes | REL | unchanged |
| Deployment `delivery.deployment` | A record that a release reached an environment | DEP | unchanged |
| Runbook `operation.runbook` (new) | What to do when a known situation happens | RUN | situation*, steps[]*, verification, rollback, escalation |
| Incident `operation.incident` | Something that went wrong in operation | INC | unchanged |
| Lesson `learning.lesson` | What was learned and why it matters | LES | unchanged |

Work items, activity reports and test results stay records with their own pages, not Knowledge templates.

## 8. Domain packs

A pack adds types; relations are shared. Field lists are settled when a pack is built.

| Pack | Types it adds |
| --- | --- |
| **Mobile and devices** | device capability (camera, location, biometrics, notifications, with why the app needs it) · offline and sync policy (what works offline, conflict resolution) · store listing and channel (store, beta channel, review notes) |
| **Data and analytics** | data source · dataset (schema, owner, refresh, retention) · pipeline (steps, schedule, inputs, outputs) · data quality rule · metric definition (formula, grain, owner) · report or dashboard |
| **AI and ML** | model (purpose, provider or trained, inputs, outputs, known limits) · prompt or instruction · evaluation (dataset, metric, threshold) · guardrail (what must never happen, how it is enforced) · agent tool (contract, permissions) · ML feature |
| **Embedded and IoT** | hardware part (board, microcontroller, sensor, actuator) · signal (unit, range, rate, source) · timing budget (deadline, period, jitter) · power budget · hazard · safety goal (integrity level) |
| **Security and compliance** | asset (including personal data) · threat (STRIDE category, attacker, entry point) · security control (preventive, detective; standard reference) · compliance obligation (regulation, clause, evidence needed) · processing record (purpose, lawful basis, retention) |
| **Infrastructure and operations** | infrastructure resource · service level objective (indicator, target, window) · alert (condition, severity, runbook) · backup and recovery (recovery point, recovery time) · cost budget |
| **Integration** | message contract (event or command schema, version, channel) · data mapping (source field, target field, transformation) |
| **Games** | mechanic · level or scene · asset · economy item |
| **Commerce and SaaS** | plan and entitlement · pricing rule · legal document (terms, privacy notice) |

### Coverage

| Kind of software | Mostly uses | Packs |
| --- | --- | --- |
| Web and SaaS applications | entities, screens, flows, roles, interfaces, data stores | Commerce and SaaS; Security and compliance |
| Mobile applications | screens, state machines, messages, configuration | Mobile and devices |
| Desktop applications | screens, components, configuration | — |
| Command line tools, libraries, SDKs | interfaces (command line, SDK), components (library), test cases | — |
| APIs and developer platforms | interfaces, roles, quality requirements, decisions | Integration |
| Data and analytics systems | entities, data stores, flows (batch, scheduled) | Data and analytics |
| AI and ML features, AI agents | components, interfaces, quality requirements, risks | AI and ML; Data and analytics |
| Embedded and IoT | components (firmware), interfaces (buses), state machines, quality requirements | Embedded and IoT |
| Games | screens, state machines, business rules | Games |
| Enterprise integration and workflow | flows (business process), external systems, interfaces | Integration |
| Infrastructure and platform engineering | nodes, environments, configuration, runbooks | Infrastructure and operations |
| Regulated and safety-critical systems | constraints, risks, test cases, decisions | Security and compliance; Embedded and IoT |

## 9. Relations

As delivered (phase 3), four rules differ from the tables below. `contains` connects items of the same family, so earlier
`plan.*` structures keep working. `supersedes` connects any two items, so a new item can replace one that uses an earlier
type name. `contributes_to` also accepts a goal or a flow, `serves` a flow, and `emits` an external system. `approved_by`
and `generated_by` stay registered, as SRS REL-003 requires, but are no longer offered.

The attributes are called details in Studio and over MCP, and each relation type lists its own (`details`). All are
optional. `associates_with` names the two ends `sourceRole` and `targetRole` instead of one `roles` field. The same two
items have a relation once, except two entities, which can be linked in more than one way. A relationship is never edited:
correcting one ends it and records another.

Every relation reads naturally from both ends ("REQ-ORDER **is verified by** TC-ORDER-1"), has endpoint rules, and may
carry attributes. "Any" means any Knowledge type, including pack types.

### 9.1 Why it exists

| Code | Reads / inverse | Meaning | From → to | Attributes |
| --- | --- | --- | --- | --- |
| `contributes_to` *(new)* | contributes to / is advanced by | Advances a goal or a success measure | requirement, use case, screen, component, decision → goal, vision | measure |
| `serves` *(new)* | serves / is served by | Exists for this kind of person | goal, requirement, use case, journey, screen → persona | — |
| `derived_from` | is derived from / gives rise to | A new item deduced from another | any → any | — |
| `refines` *(new)* | refines / is refined by | The same intent in more detail | same family → same family | — |
| `based_on` *(new)* | is based on / underpins | Relies on an assumption; if refuted, needs review | any → assumption | — |

### 9.2 Structure

| Code | Reads / inverse | Meaning | From → to | Attributes |
| --- | --- | --- | --- | --- |
| `contains` | contains / is part of | Structural composition | component → component; entity → entity; node → node | — |
| `associates_with` *(new, symmetric)* | is associated with | Two entities are related | entity ↔ entity | multiplicity, roles |
| `depends_on` | depends on / is needed by | Cannot be done, or is not valid, without the other | any → any | strength (blocks, needs, prefers) |

### 9.3 Behaviour

| Code | Reads / inverse | Meaning | From → to | Attributes |
| --- | --- | --- | --- | --- |
| `triggers` *(new)* | triggers / is triggered by | Starts a flow or a transition | event, persona, external system, screen, flow → flow, state machine, use case | condition, schedule |
| `participates_in` *(new)* | takes part in / involves | Has a role in a flow or use case | persona, component, external system, role → flow, use case | role |
| `emits` *(new)* | emits / is emitted by | Produces a domain event | component, flow, use case → domain event | — |
| `reacts_to` *(new)* | reacts to / is handled by | Does something when the event happens | component, flow, business rule → domain event | — |

### 9.4 Data

| Code | Reads / inverse | Meaning | From → to | Attributes |
| --- | --- | --- | --- | --- |
| `reads` *(new)* | reads / is read by | Uses this data | component, flow, screen → entity, data store | — |
| `writes` *(new)* | writes / is written by | Creates or changes this data | component, flow, screen → entity, data store | operations (create, update, delete), sourceOfTruth |
| `stores` *(new)* | stores / is stored in | Physically holds this data | data store → entity | — |
| `flows_to` *(new)* | flows to / receives from | Data moves from one to the other | data store, component, external system, pack data types → the same | frequency, format |

### 9.5 Realisation

| Code | Reads / inverse | Meaning | From → to | Attributes |
| --- | --- | --- | --- | --- |
| `satisfies` | satisfies / is satisfied by | A design element meets a requirement | component, interface, data store, decision, specification, screen, flow, state machine → requirement types, business rule, use case | — |
| `implements` | implements / is implemented by | A component realises a contract or specification | component → interface, specification, state machine | — |
| `exposes` *(new)* | exposes / is exposed by | A component offers an interface | component, external system → interface | — |
| `uses` *(new)* | uses / is used by | Calls or talks to at run time | component → component, interface, external system, data store | protocol, mode (sync, async), purpose |

### 9.6 Deployment

| Code | Reads / inverse | Meaning | From → to | Attributes |
| --- | --- | --- | --- | --- |
| `runs_on` *(new)* | runs on / hosts | Is deployed to | component, data store → node, environment | instances, environment |

### 9.7 Governance

| Code | Reads / inverse | Meaning | From → to | Attributes |
| --- | --- | --- | --- | --- |
| `governs` *(new)* | governs / is governed by | Applies to this, and must be followed when building it | decision, constraint, specification, business rule, quality requirement → component, interface, data store, screen, flow, entity | — |

### 9.8 Security

| Code | Reads / inverse | Meaning | From → to | Attributes |
| --- | --- | --- | --- | --- |
| `grants` *(new)* | grants access to / is accessible to | A role may act on this | role → screen, interface, entity, flow, data store | actions, condition |
| `holds` *(new)* | holds / is held by | A kind of person has this role | persona, external system → role | — |
| `protects` *(new)* | protects / is protected by | Guards an asset | decision, component, specification, pack control → entity, data store, component, pack asset | — |

### 9.9 Risk and resolution

| Code | Reads / inverse | Meaning | From → to | Attributes |
| --- | --- | --- | --- | --- |
| `threatens` *(new)* | threatens / is threatened by | Endangers this | risk, pack threat or hazard → any | — |
| `mitigates` *(new)* | mitigates / is mitigated by | Reduces a risk's likelihood or impact | decision, requirement, component, test case, runbook, pack control → risk, pack threat or hazard | — |
| `resolves` *(new)* | resolves / is resolved by | Settles an open question | decision → open question | — |
| `conflicts_with` *(symmetric)* | conflicts with | Both cannot hold; needs a decision | any ↔ any | — |

### 9.10 Verification and lifecycle

| Code | Reads / inverse | Meaning | From → to | Attributes |
| --- | --- | --- | --- | --- |
| `verifies` *(new)* | verifies / is verified by | A test checks that this is met | test case, pack evaluation → requirement types, business rule, interface, use case, state machine, flow | criteria |
| `validates` | validates / is validated by | People's evidence confirms or refutes it | feedback, lesson → goal, assumption, requirement, journey, persona | outcome (confirms, refutes) |
| `supersedes` | supersedes / is superseded by | Replaces an earlier item of the same type | decision, specification, release, interface → the same type | — |
| `references` | references / is referenced by | Related, when nothing else fits. Use sparingly | any → any | — |

**Retired from the design vocabulary:** `approved_by` and `generated_by` record provenance, which DevWeave already
keeps on every revision and review. Existing edges stay readable.

### 9.11 Which relation to use

| If you mean | Use |
| --- | --- |
| "This is a more detailed version of that" | `refines` |
| "This came out of that, but is a different thing" | `derived_from` |
| "This design meets that requirement" | `satisfies` |
| "This component fulfils that contract" | `implements` |
| "This calls that at run time" | `uses` |
| "This rule or decision must be followed when building that" | `governs` |
| "This cannot happen until that is done" | `depends_on` |
| "A test proves this" | `verifies` |
| "Users confirmed this is right" | `validates` |
| "Where this sits in the plan" | the plan outline, not a relation |

## 10. Readiness

Every template defines two levels, checked over fields and relations. They are advice in Studio and for the assistant,
and the input to the decision view and the implementation bundle.

| Type | Ready to decide | Ready to build |
| --- | --- | --- |
| Functional requirement | description; at least one testable criterion; priority; `contributes_to` a goal or `serves` a persona | also: `is satisfied by` a component, screen or flow; `is verified by` a test case; error cases recorded; no open blocking question; no unresolved conflict |
| Component | responsibility; kind | also: technology, or a governing specification; its interfaces exposed and used; data it reads and writes; `runs_on` a node or environment; governing decisions accepted |
| Interface | protocol; purpose | also: every operation has input, output and errors; authentication; versioning; `is verified by` a test case |
| Entity | description; attributes named | also: every attribute typed; identifier; `is stored in` a data store; invariants recorded |
| Screen | purpose; key content | also: actions with results; empty, loading and error states; `grants` from the roles that may see it; `satisfies` a requirement |
| Decision | context; at least two options with pros and cons; criteria | accepted; `resolves` its question, or `governs` the items it applies to |
| Quality requirement | measurable target and condition | also: verification method; `governs` the components it constrains |

## 11. Views

**Decision view (for a person).** When a person reviews an item, a plan, or a decision, DevWeave shows on one page:
its facets; for a decision, the options scored against the criteria; the risks that threaten it and what mitigates
them; open questions linked to it; readiness gaps; and the impact list: everything that depends on, satisfies, is
based on or is governed by it, so approving or changing it shows its consequences first.

**Implementation bundle (for an agent).** When an agent claims a work item linked to an item, it receives that item
and, following the relations:

| From the item | It receives |
| --- | --- |
| A functional requirement | its acceptance criteria and error cases; the components, screens and flows that satisfy it; the test cases that verify it; the business rules, constraints, decisions and quality requirements that govern those; the entities they read and write, with their stores; the roles that may use it; the terms used |
| A component | its responsibility; the interfaces it exposes and uses, with operations; the data it reads and writes; its state machines and flows; everything that governs it; where it runs; its configuration |
| An interface | its operations; the component that implements it; the entities in its inputs and outputs; the roles granted on it; its tests |

The bundle is capped in size, and anything above the agent's classification limit is left out, as today.

As delivered (phase 4, first part): the bundle comes with claimed work, and `get_implementation_bundle` reads it again or
for any item. The linked item is given at the revision the work was approved for. The rules for what is followed are in
`BundleSelection`. Terms are found by the words the texts use, and an interface's entities by their names, because no
relation says it. Designs with few relations say most by their outline, so the part an item is in, what it is broken down
into and the rules beside it count too, and work nobody linked brings the items its text names. Configuration items follow with that type in phase 5. Studio shows a person what an agent receives.

## 12. The template format

Every type, universal or pack, has one template, owned by the platform and versioned. It contains:

| Part | Example: functional requirement |
| --- | --- |
| Name, category, prefix | "Functional requirement", Requirements, REQ |
| Use it for / not for | One observable behaviour. For how fast or reliable, use a quality requirement |
| Fields | Each with a label, help text, an example, whether it is required, and how it is entered (text, long text, list, table, choice) |
| Facets | The common facets, the same on every type |
| Quality checklist | Each criterion is observable and testable; no vague words such as "fast" or "easy"; one behaviour per requirement |
| Typical relations | `contributes_to` a goal, `serves` a persona, `is satisfied by` a component or screen, `is verified by` a test case, `is governed by` business rules |
| Readiness | Ready to decide and ready to build, as in section 10 |
| Worked example | A complete, filled-in requirement |
| Version | 1.1 adds story, Given/When/Then and error cases to 1.0 |

**One source, every reader.**

- **The schema** uses only standard JSON Schema keywords. Labels, help text and examples are the standard `title`,
  `description` and `examples` keywords, so validation is unchanged and any agent that reads JSON Schema understands
  them. The facets are a shared part included in every schema.
- **The guidance** (use it for, not for, checklist, typical relations, readiness, worked example, input hints) sits
  beside the schema in the type definition, so it can never affect validation.
- **Studio** builds a guided form for every type from its template, with help beside each field, the checklist and
  readiness while editing, and inverse labels in "Connected to". The JSON editor stays for experts.
- **Agents** get the catalogue summary from `list_schemas` (name, category, use it for), the full template from a new
  `get_template` tool, each relation's meaning, inverse, endpoints and attributes from `list_relation_types`, and the
  implementation bundle with their claimed work.
- **The DevWeave assistant** builds items from the templates in the planning chat and checks them against the
  checklist and readiness.

How a functional requirement's form would look:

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
│ Acceptance criteria *                                    [+ Add]     │
│  AC-1  Given an available date, when I order, I get a confirmation   │
│  AC-2  Dates less than two days away cannot be chosen                │
│ Error cases                                              [+ Add]     │
│  Payment declined → the order is kept for 30 minutes, then released  │
│                                                                      │
│ Priority ( Must ) ( Should ) ( Could )  Value ( High )  Effort ( M ) │
│                                                                      │
│ Ready to decide ✓    Ready to build: needs a test case, a screen     │
└──────────────────────────────────────────────────────────────────────┘
```

## 13. Compatibility and delivery

**Compatibility.** Existing types are enriched as version 1.1 with optional fields only, so every saved item still
validates. An item keeps the type and schema version it was created with, and its revisions must use that version, so
existing items stay on 1.0 (which therefore stays published) while new items use 1.1. Every 1.0 field is in 1.1 with
the same rules, so the 1.1 template's help applies to 1.0 items too. New types start at 1.0. New relation types are added; stricter endpoint rules (for example `implements`
becoming component → interface, specification or state machine) apply to new edges only, and existing edges are
listed for review. Relation attributes are optional and empty on existing edges. The `plan.test` rule is replaced by
the test case type. Tenant extensions come later, as the specification catalogue's overlays do today.

**Delivery.**

| Phase | Delivers | Done when |
| --- | --- | --- |
| 1. Template format and facets (delivered 2026-12-06) | Template structure, shared facets, labels and help on the 15 existing schemas (1.1), `get_template`, richer `list_schemas` | An agent picks a type and fills it correctly from the template alone |
| 2. Studio forms (delivered 2026-12-06) | A guided form for any template; inverse labels; readiness shown | No type needs the JSON editor for ordinary editing |
| 3. Core universal types and relations (delivered 2026-12-07) | 16 new types: the 13 core ones, domain event, deployment node and environment; the 24 new relations with endpoint rules; relation attributes; adding relations after the first plan, by a person in Studio and as an agent's proposal a person approves | A planning chat can describe a whole application in the catalogue |
| 4. Readiness and views | The implementation bundle on claimed work (delivered 2026-12-07); readiness checks; the decision view with impact | An agent builds a work item from its bundle with no follow-up questions in a test set |
| 5. Extended universal types | The 6 remaining extended types: use case, code list, journey, message, configuration item, runbook | — |
| 6. Packs | Packs built in the order decided (section 14), each switchable per project | A project in that domain records its design without notes or workarounds |

Phase 3 adds relation attributes to relationships: a small schema per relation type, checked when a relationship is
created, like content is checked against a type's schema.

## 14. Decisions

All eight recommendations were accepted on 2026-12-06. On 2026-12-07 phase 3 gained three types from phase 5 and a way
to add relations after the first plan (section 13).

| # | Question | Decision |
| --- | --- | --- |
| 1 | Adopt the three layers: common facets, universal types, domain packs? | Yes. It covers most software without a hundred types for everyone |
| 2 | Facets inside each item's content (a shared schema part) rather than new columns on every item? | Yes for now: no database change; indexed later if filtering needs it |
| 3 | Adopt the 37 universal types (22 core) and the 33 relations? | Yes |
| 4 | Give relations their own attributes, checked against a schema per relation type? | Yes. Without them "uses" and "writes" cannot tell an agent enough to build |
| 5 | Readiness rules: advice only first, or a gate that stops an agent claiming work that is not ready to build? | Advice first, then a gate an Owner can turn on per project |
| 6 | Which packs first? | Security and compliance, then Data and analytics, then AI and ML, then Mobile and devices |
| 7 | Enrich existing types in place (version 1.1, optional fields only)? | Yes, so no existing item breaks |
| 8 | Narrow `implements`, and retire `approved_by` and `generated_by` from the design vocabulary? | Yes, for new edges; existing edges kept |
