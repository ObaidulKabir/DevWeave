# Proposal: plan a new product in a chat with the DevWeave assistant

Status: proposal, decisions needed (section 13) · Date: 2026-12-05 · Builds on
[the native design assistant](native-design-assistant.md)

## 1. Summary

Today a new product reaches DevWeave only through a customer-connected designing agent: the Owner sets up an agent,
explains the idea in that agent's own tool, and later receives one large plan bundle to approve. Nothing in DevWeave
talks the idea through with them, and the DevWeave assistant can only explain items that already exist.

This proposal adds a **planning chat**: the Owner opens a new application, describes the idea, and the DevWeave
assistant works it into a complete design with them. It asks what it needs to know, reasons about options and their
tradeoffs, recommends a technology stack through the existing specification catalogue, and builds the whole knowledge
graph itself: goals, assumptions, requirements with acceptance criteria, constraints, decisions, components,
interfaces, risks, releases, relations and work items.

It builds that graph in a **draft** the Owner watches grow next to the chat, then submits it through the same plan
import path a designing agent uses. One "Approve and build" from the Owner turns the draft into the real graph. After
that the conversation continues: "add a loyalty programme" becomes an expansion proposal, a card in the chat, approved
with one click.

The rule from the first proposal holds: **the assistant proposes, people decide.** It never approves its own work,
never writes code, and every item it creates says it came from the assistant.

## 2. The problem

| What happens today | Why it hurts |
| --- | --- |
| A new idea needs a designing agent set up and running before anything happens in DevWeave | Owners without an agent, or without the skill to drive one, cannot start |
| The idea is discussed outside DevWeave | The reasons behind choices are lost; only the final bundle arrives |
| The plan arrives as one large bundle | Owners approve dozens of items they never discussed, or reject the lot |
| Stack choices sit in a catalogue the Owner rarely sees until an agent proposes them | Decisions with long-term cost are made implicitly |
| The DevWeave assistant only explains what exists | It cannot help at the point where help matters most: the blank page |

## 3. Goals and non-goals

**Goals**

1. Run a guided conversation that turns a rough idea into a complete, reviewable product design.
2. Ask before assuming: when something matters and is unknown, ask the Owner, offering choices where possible.
3. Explain every recommendation with its tradeoffs, and record the reason on the item or relation it shaped.
4. Decide the technology stack topic by topic through the existing specification catalogue.
5. Build the knowledge graph itself, valid against the catalogue's schemas, with no manual data entry by the Owner.
6. Let the Owner approve the whole design, or part of it, without leaving the chat.
7. Keep growing the design after the first approval, through the same chat.

**Non-goals**

- Approving, locking, or building anything without the Owner's click.
- Writing, reading or running source code, or touching the git repository.
- Replacing execution agents, or claiming and doing work.
- Working while the Owner is away (no unattended background planning in this version).
- Remembering anything across projects, or learning from one tenant to serve another.

## 4. What changes about the assistant's role

The first proposal said original design belongs to designing agents and the assistant explains, checks and rewords.
This proposal lets the assistant **be the designing agent** for a project, natively, under the same authority rules a
connected planning agent has.

| | DevWeave assistant, planning chat | Customer's designing agent |
| --- | --- | --- |
| Starts | When the Owner opens a planning chat | When the customer runs their agent |
| Talks to the Owner | Inside Studio, in the chat | In the agent's own tool, outside DevWeave |
| Builds | A draft in DevWeave, then the same plan import proposal | The plan import proposal directly |
| Records why | Rationale on every item and relation, plus the conversation | Whatever the agent chooses to write |
| May approve | Never | Never |
| Pays | Metered and billed to the tenant (cost + 10%) | The customer's own model account |

Both can work on the same project. If a designing agent is also connected, the assistant reads what it proposed and
the agent reads what the assistant proposed; neither can approve the other's work.

**Identity.** Everything the assistant proposes is attributed to the workspace's assistant identity (the one created
when the assistant was turned on), with "planning with Jane" recorded on the proposal. Because the assistant proposes
and Jane approves, the existing rule that nobody approves their own proposal is respected.

## 5. The conversation

A planning chat moves through five phases. The current phase shows at the top of the screen. The assistant moves on
when the exit test is met and says so, and the Owner can go back to any phase at any time.

| Phase | What happens | It produces | Moves on when |
| --- | --- | --- | --- |
| **1. Understand** | Short interview: the problem, who has it, how they cope today, what success looks like, scope, budget, deadline, must-haves and must-nots | A product brief: goals, assumptions, constraints, success measures | The Owner confirms the brief ("Yes, that's it") |
| **2. Decide the stack** | Walks the open specification topics in dependency order (`next_open_topics`): backend language and framework, architecture style, API style and versioning, database engine and access, authentication, file storage, frontend framework, test framework, source-code policy and agent approval. For each: options, tradeoffs, a recommendation fitted to the brief | Specification decisions, proposed for approval. A needed topic the catalogue lacks is proposed as a catalogue extension (`propose_spec_overlay`) | Every required topic is decided or explicitly deferred |
| **3. Design** | Breaks the product into capabilities, then requirements with testable acceptance criteria, non-functional requirements, decisions, components and interfaces, risks with mitigations, releases | The draft graph, growing turn by turn, valid against the schemas | The draft has no validation problems and the Owner asks to review |
| **4. Review and build** | A summary of the whole draft; the Owner approves all of it or ticks what to keep | A plan import proposal, then the real graph once approved | The plan is materialized |
| **5. Grow** | New ideas, changes, "what if" questions on the approved plan | Expansion, revision and work proposals, each approved in the chat | Ongoing |

**How it reasons, every turn.**

1. Read the current state: the brief, decided specifications, the draft, and anything already approved.
2. Find the most important unknown that blocks progress in this phase.
3. Either ask the Owner about it, with choices when there are natural options, or, if it can decide safely from what
   it knows, decide, record the reason, and say what it decided so the Owner can overrule it.
4. Change the draft in small, explained steps ("added CON-LEAD because custom cakes need two days").
5. Check the draft against the schemas and the import rules, and fix its own mistakes before showing them.

**What it will not do.** Invent facts about the Owner's business; it asks. Make a choice with real cost (a paid
service, a hard deadline, dropping a must-have) without the Owner's explicit say. Ask more than one question at a time
unless they are quick choices.

## 6. User experience

### 6.1 Where it appears

1. **New application:** two ways to start: "Plan it with the DevWeave assistant" and "Connect a designing agent".
2. **Getting started checklist:** step 3, "Your agent designs the plan", offers the planning chat as an option.
3. **Application menu:** "Planning chat" for any application whose plan is empty or published.
4. **Knowledge, Plan map and Plan outline:** items created from the chat carry a small "from the planning chat" link
   that opens the conversation where they were discussed.

### 6.2 Main screen

```
┌ Cake Shop · Planning chat ────────────────────────────────────────────── spent $0.42 of $5.00 ┐
│ 1 Understand ── 2 Decide the stack ── 3 Design ── 4 Review and build ── 5 Grow                │
├────────────────────────────────────────────────┬──────────────────────────────────────────────┤
│ DevWeave assistant                             │ Draft v7 · 0 problems                        │
│ How do customers order cakes today?            │ [Brief] [Stack] [Plan tree] [Work] [Changes] │
│  ( In the shop )  ( Phone or WhatsApp )        │                                              │
│  ( Some online )  ( Type my own answer )       │ ▾ goal  CAKE      Online cake ordering       │
│                                                │   ▾ req  ORDER   Order a custom cake         │
│ You                                            │       AC-1 Choose size, flavour, date        │
│ Mostly WhatsApp. Custom cakes need two days.   │       AC-2 At least two days' notice         │
│                                                │   ▸ req  PAY     Pay by card                 │
│ DevWeave assistant                             │   ▸ dec  ADR-1   Hosted payment page         │
│ So two days' notice is a hard rule. I added it │   ▸ risk RISK-1  Two orders for one slot     │
│ as a constraint and tied the order date to it. │   ▸ con  CON-LEAD Two days' notice           │
│ ┌ Draft updated ────────────────────────────┐  │                                              │
│ │ + CON-LEAD  Two days' notice (constraint) │  │ Changed in v7:                               │
│ │ ~ ORDER AC-2 now says "at least two days" │  │  + CON-LEAD                                  │
│ │ [Show in draft]  [Undo]                   │  │  ~ ORDER AC-2                                │
│ └───────────────────────────────────────────┘  │                                              │
├────────────────────────────────────────────────┤                                              │
│ Message the assistant…                  [Send] │                                              │
└────────────────────────────────────────────────┴──────────────────────────────────────────────┘
```

The chat is on the left, the draft on the right. The draft has five tabs: **Brief** (goals, assumptions, success
measures), **Stack** (decided and open specification topics), **Plan tree** (the outline, with each item's content on
click), **Work** (releases and work items), and **Changes** (what each turn added, changed or removed). Anything in the
draft can be clicked to "Ask about this" or "Change this", which drops a reference into the message box.

### 6.3 What appears in the chat

| Card | When | Actions |
| --- | --- | --- |
| **Quick choices** | The assistant asks something with natural options | Click a choice, or type your own answer |
| **Decision** | A specification topic (for example `db.engine`) or a design choice with real tradeoffs (recorded as an `architecture.decision` item) | Choose an option; "Compare in detail"; "Decide later" |
| **Draft updated** | The draft changed this turn | "Show in draft"; "Undo" (reverts that turn's changes) |
| **Brief to confirm** | End of phase 1 | "Yes, that's it"; "Change something" |
| **Ready for your approval** | A proposal is waiting (specification, first plan, expansion, work) | "Review and approve"; "Approve all"; "Keep editing" |
| **Spending** | 80% of the chat's budget is used | "Raise this chat's budget" (Owners and Admins) |

Decision card:

```
┌ Decide: how customers pay (design decision) ────────────────────────────┐
│ ● Hosted payment page        Recommended for you                        │
│   Fastest to ship. Card data never touches your servers.                │
│ ○ Payment form in the app    More control over the look; more security  │
│   work and a yearly card-security review.                               │
│ ○ Pay on collection          No online payment; no-shows cost you.      │
│ Your choice and the reason become ADR-1; it also shapes RISK-3.         │
│ [Choose the hosted page]  [Compare in detail]  [Decide later]           │
└─────────────────────────────────────────────────────────────────────────┘
```

Approval card:

```
┌ Ready for your approval: the first plan for Cake Shop ──────────────────┐
│ 4 goals · 18 requirements (52 acceptance criteria) · 6 decisions        │
│ 5 risks · 3 releases · 24 work items · 31 relations                     │
│ Checked against the schemas: no problems.                               │
│ Proposed by the DevWeave assistant, planning with you.                  │
│ [Review and approve]  [Approve all and build]  [Keep editing]           │
└─────────────────────────────────────────────────────────────────────────┘
```

### 6.4 Review and build

"Review and approve" opens the whole proposal in a tree with a checkbox on every item and work item (the existing
partial approval of plan imports). Unticking an item unticks what only makes sense with it, with a note ("PAY-REFUND
depends on PAY and was unticked too"). The footer reads "Build 46 of 48 items". After building, the chat says what was
created and links to the Plan map. Items left out stay in the draft, so "add refunds back" later is one message.

### 6.5 States and trust cues

| Situation | What the Owner sees |
| --- | --- |
| Assistant turned off | "The DevWeave assistant is off for this workspace" and, for admins, a link to Settings |
| Chat budget nearly used | The Spending card; at the limit the assistant stops and says so |
| Monthly budget used | As today: the assistant stops, or warns if the workspace is set to warn |
| A designing agent changed the plan meanwhile | "The plan changed since this draft (2 new items). Reload them into the draft?" |
| A proposal was rejected in Studio | The chat says which and why, and offers to revise it |
| Provider slow or down | Automatic fallback to the secondary provider; otherwise a retry button |
| Every assistant message and every item it created | An "AI-generated" label; on items, a link to the conversation |

## 7. How it works

```mermaid
sequenceDiagram
    participant O as Owner in Studio
    participant A as DevWeave API
    participant L as Planning loop
    participant M as Model provider
    participant S as Planning services
    O->>A: Message ("Mostly WhatsApp, two days' notice")
    A->>L: Reply, with the chat's state and budget
    L->>M: Instructions, state, recent messages, tools (streamed)
    M-->>L: Tool call: draft.add_item(CON-LEAD …)
    L->>S: Validate against schema
    S-->>L: Valid
    L->>M: Tool result
    M-->>L: Message for the Owner
    L-->>O: Streamed text, then the "Draft updated" card
    L->>A: Save messages, draft v7, usage and audit
```

**The planning loop.** Each Owner message starts one reply. The loop sends the model its instructions for the current
phase, the chat's state, the recent messages and the tools, then runs any tool calls the model makes and sends back
the results, until the model writes a message for the Owner. A reply is limited to 12 tool calls and to the chat's
remaining budget. Every model call goes through `AssistantService.RunAsync`, so pricing, limits, failover, billing and
audit work exactly as they do now, under the purpose `planning`.

**State the model always gets**, in a fixed order so the provider's prompt caching reuses it: phase instructions, the
brief, decided specifications, a compact view of the draft (keys, titles, types, parents, open problems), and the
last messages. Older messages are folded into the brief and decisions as the chat goes, so a long chat does not grow
the cost of every turn.

**Tools.** The model can only use these. None of them approves anything.

| Group | Tools | What they touch |
| --- | --- | --- |
| Read | `read_plan`, `read_item`, `search_knowledge`, `list_schemas`, `list_relation_types`, `next_open_topics`, `list_spec_options`, `get_effective_spec` | The project, within the workspace's sharing limit |
| Draft | `draft_add_item`, `draft_update_item`, `draft_remove_item`, `draft_move_item`, `draft_relate`, `draft_add_work`, `draft_link_work`, `draft_validate`, `update_brief` | Only this chat's draft. Free to change, nothing to approve |
| Ask | `ask_owner` (a question, optional choices), `offer_decision` (a decision card) | The chat |
| Propose | `propose_spec_decisions`, `propose_plan` (the draft, as a plan import), `propose_expansion`, `propose_work` | Creates the same proposals a designing agent creates, waiting for the Owner |

The read and propose tools call the existing planning services (the ones behind `propose_initial_plan`,
`propose_plan_expansion`, `propose_work_item` and the specification tools), not the database directly, so every rule a
designing agent meets applies to the assistant too: schema validation, relation endpoint rules, classification limits,
idempotency and audit.

**The draft.** A draft is a working copy of the plan in the same shape as a plan import proposal, versioned on every
turn that changes it, so "Undo" and the Changes tab are simple. `draft_validate` runs the same validation plan import
runs, so a draft with no problems can be proposed without surprises. The draft never appears in Knowledge or the Plan
map; only an approved proposal does.

**Model gateway.** The provider port gains two things the planning chat needs: tool calling (tools described once as
JSON Schema, translated for each provider) and streaming. Failover keeps working; if the primary fails partway through
a reply, the fallback continues that reply with the same tools.

**Authority.** When a planning chat starts, the assistant identity is given a planning grant on that one project
(read and propose knowledge, up to the workspace sharing limit). It appears on the Access page as "DevWeave assistant"
and the Owner can revoke it like any agent's grant. Proposals are created under that identity, so the Owner approves
them as they would a designing agent's.

**New records.**

| Record | Holds |
| --- | --- |
| Planning chat | Project, who started it, phase, status, budget for the chat, amount spent |
| Chat message | Who wrote it (Owner, assistant), text, cards with their choices, tool calls and their results, usage link |
| Draft version | The plan in import shape, the brief, validation problems, what changed from the previous version |

All follow the existing tenant rules: row-level security, audit records, no cross-tenant reads.

## 8. Safety and governance

- **Authority:** proposal-only by construction. There is no tool that approves, locks, verifies or claims work.
  Every proposal waits for the Owner, in the chat or in Studio.
- **No self-approval:** proposals are the assistant's; approvals are the Owner's.
- **Second approver:** section 13, decision 3. The existing rule covers revisions drafted with the assistant; the
  planning chat needs its own answer because a solo founder is the main user.
- **Sharing limit:** the assistant reads only what is within the workspace's limit (Internal by default). Items it
  creates default to Internal; it proposes Confidential only when the Owner asks, and never Restricted.
- **What leaves DevWeave:** the Owner's chat messages and the project content the loop selects go to the model
  provider. The chat says this on its first screen. Content is excluded from training, as today.
- **Injection:** content written by other agents is passed as data. The tools can only draft and propose, so a hidden
  instruction cannot approve or change anything real.
- **Cost:** a per-chat budget on top of the workspace's monthly budget and per-person daily limit; the loop stops at
  any of them.
- **Audit:** every model call, tool call and proposal is recorded with the chat it came from, so "why does this
  requirement exist?" always has an answer.

## 9. Model, cost and billing

**Model.** Planning needs a strong reasoning model; the cheap model used for quick answers is not enough to design a
product well. The proposal is to choose the model **per purpose** in configuration: the quick-answer purposes stay on
the current model, and `planning` uses a stronger one with more thinking allowed in phases 2 and 3. The recommended
planning model is Claude Sonnet 5 once the Anthropic account has credit (already priced in configuration at $2 per
million input tokens and $10 per million output tokens). Until then, a stronger OpenAI model can be configured, priced
from OpenAI's page before it is enabled. Section 13, decision 2.

**Estimated cost of a full planning chat** on Claude Sonnet 5, before the 10% margin. Assumptions: 40 Owner messages,
about two model calls per reply, prompt caching on the stable state.

| Part | Tokens | Cost |
| --- | --- | --- |
| Cached state read back (80 calls × 22,000) | 1,760,000 at $0.20 / million | $0.35 |
| New input (80 × 5,000) | 400,000 at $2 / million | $0.80 |
| Cache writes (80 × 3,000) | 240,000 at $2.50 / million | $0.60 |
| Output, including the plan itself (80 × 1,500 + 30,000) | 150,000 at $10 / million | $1.50 |
| **Total** | | **about $3.25, billed about $3.60** |

A short chat that refines an existing plan costs well under $1. The same full chat on gpt-4o-mini would cost about
$0.30, but the design would be noticeably weaker. Real numbers come from metering the first chats.

**Budget.** Each chat has its own budget, $5 by default, that an Owner or Admin can raise. The workspace's default cap
of $20 a month allows about five full planning chats; workspaces that plan often should set their own budget.

## 10. Delivery plan

| Phase | Delivers | Done when |
| --- | --- | --- |
| 1. Gateway | Tool calling and streaming in the provider port, for both providers; per-purpose model choice | A test conversation uses tools on each provider, and failover mid-reply continues the reply |
| 2. Chat and draft | Planning chat, messages, draft versions, read and draft tools, `ask_owner`, the main screen with the draft panel | An Owner can reach a valid draft of a small product; Undo and Changes work |
| 3. Decide the stack | Specification tools, decision cards, proposing specification decisions | Every required topic is decided or deferred from the chat |
| 4. Review and build | `propose_plan`, the approval card, partial approval from the chat, attribution and links back to the chat | A draft becomes the real graph with one click, and every created item links to its conversation |
| 5. Grow | Expansion and work proposals from the chat on a published plan; handling changes made by others | "Add a loyalty programme" ends as an approved expansion without leaving the chat |

Before phase 2 ships, a small evaluation set (three or four product ideas with what a good plan must contain) is built
so prompt and model changes are checked against it rather than guessed.

Dependency: the plan import currently refuses some nested plans (a child that has children of its own is attached
before its parent). A fix is in progress; phase 4 needs it.

## 11. How we will know it works

- Share of new applications whose first plan came from a planning chat, and time from "new application" to an
  approved plan.
- Share of proposed items the Owner approves, edits, or leaves out.
- Rejections and "Undo" per chat, as a quality signal.
- Questions asked by the assistant per chat, and how often the Owner chose "Type my own answer" (choices that missed).
- Cost per chat against the estimate, and per approved item.
- Later: how many items from a planning chat are changed within a month of approval.

## 12. Risks

| Risk | Mitigation |
| --- | --- |
| The design sounds right but is shallow or wrong | Strong model for planning, the evaluation set, reasons recorded on every item, the Owner reviews before building |
| The assistant invents facts about the business | Instructions and the `ask_owner` tool make asking the default; the brief must be confirmed before design starts |
| Owners approve everything without reading | Small explained steps during the chat, a summary before approval, items labelled as from the assistant |
| Long chats become slow and expensive | State folded into the brief, prompt caching, per-chat budget |
| The draft goes stale while an agent changes the plan | The chat detects changes and offers to reload them; proposals are validated again when submitted |
| Invalid plans from the model | Every draft change is validated; the model sees the problems and fixes them before proposing |
| Content leaves the platform | Off by default, a notice in the chat, the sharing limit, no source code, no training |
| Provider outage mid-chat | Failover to the secondary provider; nothing is lost because each turn is saved |

## 13. Decisions needed

| # | Question | Recommendation |
| --- | --- | --- |
| 1 | Does the assistant build the graph through proposals the Owner approves, or write approved knowledge directly? | Through proposals, with "Approve all and build" in the chat. Direct writes would skip the review every other agent goes through |
| 2 | Which model plans? | Claude Sonnet 5 for `planning` once Anthropic has credit; a stronger OpenAI model as the interim; keep gpt-4o-mini for quick answers only |
| 3 | Must a second person approve plans built in the chat? | No, for the planning chat. The Owner directs the assistant as they would their own designing agent, and most first plans come from one person. Keep the existing rule for single revisions drafted with the assistant |
| 4 | Who can start a planning chat? | Owners and Admins. A planning chat proposes design and spends budget |
| 5 | Budget for one chat | $5 by default, raisable by Owners and Admins |
| 6 | Existing applications | New and empty applications first (phases 2 to 4); planning on published plans in phase 5 |
