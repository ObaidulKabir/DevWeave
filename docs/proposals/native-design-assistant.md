# Proposal: a native design assistant in DevWeave

Status: proposal, decisions recorded · Date: 2026-12-04

## 1. Summary

Today a reviewer who asks the designing agent a question waits until that agent next checks in, which may be hours or
never. Agents also cannot revise an item, so a rejection leaves the item stuck until a person rewrites it by hand.

This proposal adds a **design assistant that DevWeave runs itself**. It answers questions about the recorded design in
seconds, checks a draft before a person reviews it, and drafts improved revisions on request. It works alongside
customer-connected designing agents rather than replacing them, and it can never approve, lock or change anything on
its own: every change it suggests becomes real only when a person chooses to use it, and then goes through normal review.

Decisions made (details in section 12):

- The platform pays the model provider and bills the tenant the provider cost plus 10%.
- The model is Claude Sonnet 5 (`claude-sonnet-5`), held in configuration so it can be changed without a release.
- Everyone with access to a project may use it, for now.
- It sees content up to Internal by default.
- A different person must approve revisions drafted with it, by default.
- It is called "DevWeave assistant" in the product.

## 2. The problem

| What happens today | Why it hurts |
| --- | --- |
| A question waits for the designing agent's next session | Review stalls; owners approve without understanding, or do not approve at all |
| Nothing answers if no agent is running | Questions can sit unanswered indefinitely |
| An agent cannot revise an item it designed | A rejection is a dead end unless a person rewrites the content by hand |
| Owners are often not specialists | They can see that a requirement reads badly but not how to fix it |
| Problems are found at review time | Untestable criteria and contradictions reach the reviewer instead of being caught first |

## 3. Goals and non-goals

**Goals**

1. Answer questions about the recorded design in seconds, citing the items it used.
2. Check a draft before a person reviews it, and point out what is unclear, untestable or contradictory.
3. Draft a better revision on request, valid against the item's schema, for a person to use or discard.
4. Keep the people in charge: nothing the assistant produces is binding.
5. Charge tenants fairly for what they use, with limits they control.

**Non-goals**

- Approving, rejecting, locking a plan, accepting proposals or creating work.
- Writing or reading source code, or running any work.
- Replacing the customer's own designing agents.
- Remembering anything between conversations beyond the recorded conversation history.
- Learning from one tenant's content to serve another.

## 4. The role

### 4.1 What it is

The design assistant is a **native, tenant-scoped helper that acts on behalf of the person asking**.

- **Native:** DevWeave runs it, so it is available the moment a tenant turns it on, with no agent to connect.
- **Acts on behalf of the asker:** it sees exactly what that person may see in that project, never more, and its output
  is attributed to "DevWeave assistant, for Jane".
- **Proposal-only:** its outputs are answers, findings and suggestions. A suggestion becomes a revision only when a
  person uses it.
- **Grounded in the record:** it answers from approved and proposed knowledge, specification decisions, relations,
  past questions and review comments, and cites what it used. When the record does not say, it says so.

### 4.2 How it differs from a designing agent

| | Design assistant (native) | Designing agent (customer-connected) |
| --- | --- | --- |
| Who runs it | DevWeave, on the platform's model account | The customer, on their own runtime |
| Available | Within seconds, whenever a person asks | Whenever its session runs and checks in |
| Knows | What is recorded in DevWeave | The record, plus whatever its own session still holds |
| Best at | Explaining, checking, rewording, drafting fixes | Original design, decisions, intent behind a choice |
| Can change design | Only by suggestion, which a person must use | Only by proposals, which a person must accept |
| Cost | Metered and billed to the tenant | Paid by the customer directly |

The two work together. When the assistant cannot answer from the record, for example "why did you choose a hosted
payment page?" when no reason was recorded, it says so and offers to send the question to the designing agent. When
the designing agent answers, that answer is part of the record and the assistant can use it next time.

### 4.3 What it does, by mode

| Mode | Asked by | It produces | Example |
| --- | --- | --- | --- |
| **Explain** | Anyone who can read the project | A streamed answer with citations | "What does AC-2 mean for a customer whose payment fails?" |
| **Check** | Reviewers, before deciding | A short list of findings, each with a severity and the text it refers to | "AC-3 cannot be tested: 'quickly' has no number" |
| **Improve** | Editors and reviewers | A suggested revision with a diff, a reason and a schema check | "Rewrite AC-1 so it covers the two-day minimum and public holidays" |
| **Route** | Automatically, inside Explain | A ready-to-send question for the designing agent | "The record does not say why. Send this to the designing agent?" |

Later, once these are trusted: suggesting how to break an item down (as expansion proposals) and suggesting work items
(as work proposals). Both reuse the existing proposal flows, so the same human gates apply.

Its possible role in source control, explaining findings and preparing decisions for people, is in
[section 13 of the source-control proposal](source-control-governance.md#13-what-the-devweave-assistant-can-do-here).

### 4.4 What it may never do

- Approve, reject, lock, accept a proposal or create work.
- Save a revision itself, or change an item in any other way.
- See anything the asking person cannot see, or anything above the tenant's sharing limit.
- Send source code, secrets or files to the model. The existing content policy check applies to every request and
  every reply.
- Act on instructions found inside knowledge content. Content written by agents is treated as data, and the
  assistant's tools can only read and suggest, so an instruction hidden in content cannot cause a change.

## 5. User experience

### 5.1 Where it appears

1. **Knowledge page, item view:** a docked assistant panel on the right, always about the selected item, with three
   modes: Explain, Check and Improve.
2. **Each content field:** next to "Ask about this", two actions: "Explain" and "Improve". Each opens the panel focused
   on that field.
3. **Questions tab:** two ways to ask. "Ask the assistant now" answers immediately. "Send to designing agent" works as
   it does today.
4. **Review queue:** after a Check has run, a small "2 findings" note on the item.
5. **Decision panel:** a one-line pre-review summary, and a "drafted with the assistant" label when the current
   revision came from a suggestion.
6. **Settings:** an Assistant section for Owners and Admins.
7. **Usage page:** assistant usage by project and person, and the monthly allowance.

### 5.2 Main flows

**Understand an item (Explain)**

1. The reviewer opens an item and types or picks a question, or clicks "Explain" on a field.
2. The answer streams in within a few seconds, with citation chips such as `CAKE-ADR-PAYMENT r1`, each linking to that
   item and revision.
3. If the record does not answer it, the panel says "The record doesn't say", with a "Send to designing agent" button
   that pre-fills the question.
4. The reviewer can follow up in the same conversation, which is kept with the item.

**Check before deciding (Check)**

1. The reviewer clicks "Check this revision".
2. Findings appear grouped by severity: must fix, should fix, worth a look. Each quotes the text concerned and says why.
3. Each finding has "Fix with a draft", which opens Improve with the finding as the instruction.
4. Findings are advice only. They never block approval.

**Fix an item (Improve)**

1. The reviewer asks for a change ("Make AC-3 measurable") or starts from a finding.
2. The assistant returns a suggested revision showing the before and after (the existing diff view), a short reason,
   and whether it passes the item's schema.
3. The reviewer can:
   - **Use this:** opens the revision editor pre-filled, with the reason "Drafted with the DevWeave assistant: …". Saving
     creates a normal revision, which then needs approval.
   - **Ask for changes:** continue the conversation.
   - **Discard.**
4. After saving, the decision panel and history show "drafted with the assistant", so later reviewers know where the
   text came from.

### 5.3 States and trust cues

| Situation | What the person sees |
| --- | --- |
| Assistant turned off | Panel shows "Turned off for this workspace" and, for admins, a link to Settings |
| Monthly budget used up | "This month's assistant budget is used. Ask an admin, or send the question to the designing agent." |
| Assisted revision, same person trying to approve | "A different person must approve revisions drafted with the DevWeave assistant." For an admin who works alone: "Turn this off in Settings if you're the only reviewer." |
| Content above the sharing limit | "This item is Confidential and isn't shared with the assistant." |
| The record does not answer | "The record doesn't say" plus the handoff to the designing agent |
| Provider slow or down | A retry button, and the handoff to the designing agent |
| Every answer and draft | An "AI-generated: check before relying on it" label, a citations list, and a Stop button while streaming |

### 5.4 Admin settings

- On or off for the workspace (off by default), with a plain notice that project content is sent to an outside model
  provider, is excluded from training, and is billed at the provider's cost plus 10%.
- Who may use it: everyone with access to the project (default). Narrower options, such as reviewers only, come later.
- Highest classification it may see: Internal (default). Confidential needs an admin to opt in; Restricted is never
  shared.
- Monthly budget for the workspace, an optional per-person daily limit, and what happens at the limit (warn or stop).
  Until an admin sets a budget, a conservative default cap applies (suggested: $20 a month).
- "A different person must approve revisions drafted with the DevWeave assistant": on by default. An admin can turn it
  off, for example in a workspace with a single owner.

## 6. How it works

```mermaid
sequenceDiagram
    participant R as Reviewer in Studio
    participant A as DevWeave API
    participant C as Context builder
    participant M as Model provider
    R->>A: Ask about CAKE-REQ-ORDER (Explain)
    A->>A: Check policy, permissions, allowance
    A->>C: Gather what this person may see
    C-->>A: Item, revisions, parent, relations, spec decisions, past questions
    A->>M: Stable project context first, then the item, then the question (streamed)
    M-->>A: Answer as it is written, with citations
    A-->>R: Stream the answer into the panel
    A->>A: Record conversation, citations, usage and audit
```

**Context builder.** DevWeave decides what the model sees, not the model. For each request it gathers, within the
asker's permissions and the sharing limit: the item and its current and last-approved revisions, its schema, its parent
and children in the outline, its relations, related approved items, the project's specification decisions, past
questions and answers, and review comments. Ordering puts the stable project context first, so the model provider's
prompt caching can reuse it across questions and cut cost and latency.

**Tools the model may call.** Read-only lookups (find a related item, read a revision, read a specification decision)
and two output tools: one that returns an answer with citations, and one that returns a suggested revision. A suggested
revision is checked against the item's schema with the same validation a saved revision gets, before the person sees it.

**Streaming.** The API streams the answer to Studio as it is generated, so the first words appear in a second or two.

**Provider boundary.** The model provider sits behind one port in Infrastructure, using the provider's official SDK,
so the domain and application layers stay free of provider code (the existing architecture tests already enforce this)
and the model or provider can change by configuration.

**New records.**

| Record | Holds |
| --- | --- |
| Assistant conversation | Who asked, about which item and revision, the messages, the citations, the mode |
| Revision suggestion | The item, the revision it was based on, the suggested content, the reason, the schema result, and whether it was used or discarded |
| Usage | Model, tokens in and out, cache reads, cost, tenant, project, person, conversation |

All three follow the existing tenant rules: row-level security, audit records and no cross-tenant reads.

## 7. Safety and governance

- **Authority:** proposal-only by construction. It has no tool that writes design, and every use of a suggestion goes
  through the existing revision and review rules.
- **Permissions:** each request runs with the asking person's visibility, never a broader service view.
- **Data shared with the provider:** only what the context builder selected, never source code, and never content above
  the sharing limit. The existing content policy check runs on requests and replies.
- **Training:** tenant content is excluded from training, consistent with the existing training policy, and the provider
  account is configured not to train on API data.
- **Injection:** knowledge text is passed as data. Because the assistant can only read and suggest, a hidden instruction
  in agent-written content cannot approve, change or leak anything outside the asker's view.
- **Provenance:** every answer and suggestion records the revisions it used, and a revision made from a suggestion stays
  labelled as drafted with the assistant.
- **Audit:** every request records who asked, what was sent, which model answered, and the cost.
- **Self-approval:** today an owner may approve a revision they wrote. Because an assistant draft could be written and
  approved by the same person in a minute, a revision saved from an assistant suggestion must be approved by a different
  Owner or Admin. This is on by default. A workspace with only one Owner or Admin would otherwise be unable to approve
  assisted revisions at all, so an admin can turn the rule off in Settings, and the decision panel says so when it
  applies. Revisions written without the assistant keep today's behaviour.

## 8. Model, cost and billing

**Model.** Claude Sonnet 5 (`claude-sonnet-5`) at $2 per million input tokens and $10 per million output tokens (list
price, November 2026). Thinking is kept short for Explain and allowed more depth for Check and Improve. Claude Sonnet 5.5
is listed at the same price and is newer, so it is worth evaluating; keeping the model in configuration makes that a
switch, not a release.

**Estimated cost per use**, before caching:

| Mode | Assumed tokens in / out | Provider cost | Billed to tenant (+10%) |
| --- | --- | --- | --- |
| Explain | 10,000 / 1,000 | $0.030 | $0.033 |
| Check | 15,000 / 2,000 | $0.050 | $0.055 |
| Improve | 15,000 / 4,000 | $0.070 | $0.077 |

Caching the stable project context lowers the input part for follow-up questions on the same project. Real numbers
come from the first weeks of metering.

**Billing: pass-through plus 10%.** The platform account pays the provider. Each request writes a usage observation
(meter "assistant tokens", execution location DevWeave-managed) against the tenant, project and person, and records
two amounts:

- the **provider cost**: tokens in, tokens out, cache writes and cache reads, each at the provider's list rate for that
  model;
- the **billed amount**: provider cost × 1.10, rounded to the cent on the invoice, not on each request.

Rules that keep this honest:

- Provider rates and the margin live in configuration with an effective date, so a price change applies from that date
  and never rewrites past usage.
- Both amounts are stored on every record, so the margin can be audited and a dispute can be answered line by line.
- Caching savings pass through: a cached read is billed at the provider's cached-read rate plus 10%.
- There is no included allowance. The workspace budget, set by an admin (or the default cap), is enforced by an
  entitlement rule whose limit is the budget and whose action is warn or stop.

The Usage page shows spend by project, person and mode, with the provider cost and the billed amount side by side for
admins.

## 9. Delivery plan

| Phase | Delivers | Done when |
| --- | --- | --- |
| 0. Foundation | Provider port and gateway, tenant settings (on/off, sharing limit, budget), metering with provider cost and billed amount, entitlement rule, audit, assistant identity | An admin can turn it on, each request records its provider cost and its billed amount (cost + 10%), and the budget stops requests at the limit |
| 1. Explain | Assistant panel, streamed answers with citations, "the record doesn't say" with handoff, conversation history | A reviewer gets a cited answer in under 5 seconds to first word, and the handoff pre-fills a question for the designing agent |
| 2. Check | Pre-review findings, queue note, decision panel summary | Findings quote the exact text, never block approval, and catch the seeded problems in a test set |
| 3. Improve | Revision suggestions with diff, reason and schema check, "Use this" into the editor, provenance labels, the second-approver rule (on by default) | A used suggestion becomes a normal revision that stays labelled, and its author cannot approve it while the rule is on |
| 4. Later | Breakdown and work suggestions through the existing proposal flows | Suggestions arrive as proposals with the same gates as agent proposals |

Each phase ships behind the workspace setting and is measured before the next starts. Before phase 1 ships, a small
evaluation set of real questions and items (with expected citations) is built so a model change can be checked rather
than guessed.

## 10. How we will know it works

- Time from a revision being proposed to a decision falls.
- Share of questions answered within a minute, and how often the answer needed the designing agent anyway.
- Share of suggestions used, edited or discarded.
- Rejections that end in a new revision instead of a stuck item.
- Cost per tenant per month against the allowance, and cost per answered question.
- Reports of a wrong or uncited answer, tracked as a quality signal.

## 11. Risks

| Risk | Mitigation |
| --- | --- |
| Confident but wrong answers, or invented reasons for a choice | Citations required, an explicit "the record doesn't say" path, handoff to the designing agent, and the AI-generated label |
| Owners rubber-stamp assistant drafts | Drafts are labelled, the assistant cannot approve, and the optional second-approver rule exists |
| Cost overrun | Per-workspace budget, per-person limits, caching, short thinking for Explain, and stopping at the limit |
| Content leaves the platform | Off by default, an explicit notice, a sharing limit, no source code, no training |
| Injection through agent-written content | Content treated as data, and read-and-suggest tools only |
| Provider outage or slowness | Retry, a clear message, and the designing-agent handoff |
| Quality shifts when the model changes | Model pinned in configuration and checked against the evaluation set before switching |
| Provider changes its prices | Rates versioned with effective dates, so billing follows the new price from that date only |
| A solo owner can't approve assisted revisions | The decision panel explains the rule and links to the setting that turns it off |

## 12. Decisions

Recorded 2026-12-04.

| # | Question | Decision |
| --- | --- | --- |
| 1 | Pricing to tenants | Pass-through of the provider cost plus a 10% margin, no included allowance |
| 2 | Who may use it by default | Everyone with access to the project. Narrower options to be decided later |
| 3 | Default sharing limit | Internal |
| 4 | Second approver for assistant-drafted revisions | On by default; an admin can turn it off |
| 5 | Name shown in the product | "DevWeave assistant" |
| 6 | Who pays the provider | The platform account, billed to the tenant |
| 7 | Model | Claude Sonnet 5 (`claude-sonnet-5`), configurable |

Still to decide later: role-based limits on who may use it, and whether Confidential content can be shared when an
admin opts in.
