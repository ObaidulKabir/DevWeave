# DevWeave terminology and workflow guide

DevWeave is the control plane for building software with AI agents. Agents design, propose and build. People decide:
approve designs, accept work, lock a plan and verify results. This guide defines the words DevWeave uses and shows the
realistic path from an idea to verified, built work.

Rule of thumb: **an agent proposes, a person decides, nothing becomes binding until a person says so.**

## 1. Terminology

### Design: what to build

| Term | Meaning | How to use it in design |
| --- | --- | --- |
| **Project** | One application or product inside a tenant, with its own members, knowledge, plan and work. | One project per unit you want to lock and build independently. It is also your modularity boundary. |
| **Knowledge item** | A named piece of design: a requirement, a decision, an architecture component. It has a key (for example `AOS-REQ-RETRY-LIMIT`) and a title. | Everything you design is a Knowledge item. |
| **Type / schema** | The kind of an item (for example `requirements.functional`, `architecture.decision`) and the shape its content must follow. | Pick the type that matches the intent. It decides what content is valid. |
| **Revision** | One version of an item's content. Every change is a new revision. | Never edit in place. A new revision resets review, so it must be approved again. |
| **Review / approval** | A person approves one specific revision. | Only approved revisions can be locked, linked to work or expanded. Agents propose but never approve. |
| **Relation** | A typed link between two items, such as `depends_on` or `satisfies`. Some carry details, such as whether a call waits for the answer. | Records how pieces connect. Add one on an item, under Connected to. `depends_on` also feeds automatic work dependencies. |
| **Specification topic / decision** | A technology or convention choice, such as the language or framework. | Settle these before building: they bind how agents work. |

### Plan: what the project is made of

| Term | Meaning | How to use it in design |
| --- | --- | --- |
| **Plan outline** | The tree of items that make up the plan. The root is the application idea. | Attach an item to include it in the plan. Unattached items are still drafts and are never locked. |
| **Plan proposal (import)** | An agent's bundle of items, outline, relations and work, sent for approval. | The usual way a first plan arrives. You approve all of it or only selected items. |
| **Expansion proposal** | An agent's suggestion for a child item under an approved parent. It arrives with a draft item. | Grows the design one step at a time: review the draft, then accept it into the outline. |
| **Relation proposal** | An agent's suggestion that two existing items are related, or that a recorded relation should say something else. | Keeps the design connected as it grows. Accept or reject each one on the Relations page. |
| **Baseline / lock / plan version** | A frozen snapshot of the approved revision of every outline item, numbered 1.0, 1.1, 2.0. A **minor** version adds or changes details. A **major** one is a new direction. | Lock when the plan is ready to build from. DevWeave suggests which kind fits and shows what happens to running work before you lock. |

### Work: what gets built

| Term | Meaning | How to use it in design |
| --- | --- | --- |
| **Work item** | One deliverable an agent can finish and check, ideally 1 to 4 hours. | Size and word it so it is claimable and testable. |
| **Dependency** | One work item waits for another to be Completed. | Defines order. Independent items run in parallel. |
| **Milestone** | A group of work around a delivery outcome. | Group and filter work. |
| **Work link** | A pin from a work item to the approved revision it delivers. | If the requirement changes, the work is flagged as built on an older revision. |
| **Work proposal** | An agent's suggestion for a work item against an approved item. | Nothing is claimable until a person creates the work item from it. |
| **Implementation bundle** | Everything the design says about building one work item, put together from the relations and given to the agent with the work. | Open "What an agent receives" on a work item or a Knowledge item to see whether the design says enough. |
| **Claim, estimate, heartbeat** | An agent takes a ready item, promises a time window, and reports progress. | The upper bound is a deadline. An overrun escalates, and another agent can take over. |
| **Reported / verified / approved** | Three separate states: the agent says it is done, a person verifies it, a person approves it. | An agent's Completed is only a claim. |

### Execution: coordinating many agents on one codebase

| Term | Meaning | How to use it in design |
| --- | --- | --- |
| **Campaign** | The coordinated build of one locked plan version. | Start it after the lock. When a newer version locks, its work that the change does not reach goes on. New work starts in a campaign on the new version. |
| **Work package** | A scoped unit of campaign work that names the requirements it implements. | Keeps code changes traceable to approved requirements. This is a separate record from a work item. |
| **Runtime, lease** | A connected agent process, and its short exclusive right to an area of the code. | Stops two agents editing the same area. |
| **Change set** | A reference to a git commit: SHA and paths, never source code. | How agents report code without sending it to DevWeave. |

### People and agents

| Term | Meaning | How to use it in design |
| --- | --- | --- |
| **Owner / Admin** | Humans who may approve, lock and decide. | Only they approve and lock. |
| **Agent** | An AI principal with a credential. | One per role or runtime, so you can see who did what. |
| **Grant / capability** | A permission: `ReadKnowledge`, `WriteKnowledge`, `ExecuteWorkflow`. | Give planners write access and builders execute access, nothing more. |

## 2. The realistic workflow

Four actors take part: the **Owner** (a person), the **Planning agent**, the **Execution agents**, and **DevWeave**,
which enforces the gates between them.

```mermaid
flowchart TD
    A["1. Set up<br/>Owner: create project, issue agent keys,<br/>grant capabilities, settle specification decisions"]
    B["2. First plan<br/>Planning agent: propose_initial_plan<br/>Owner: review and approve (all or selected items)"]
    C["3. Review the design<br/>Owner: approve each Knowledge revision"]
    D["4. Grow the design<br/>Planning agent: propose_plan_expansion<br/>Owner: review draft, accept into outline"]
    E["5. Define the work<br/>Planning agent: propose_work_item<br/>Owner: create work item (linked and wired)"]
    F{"6. Ready to lock?<br/>Every outline item approved,<br/>decisions settled, work sized"}
    G["7. Lock a slice<br/>Owner: lock baseline vN"]
    H["8. Build<br/>Execution agents: claim, work, heartbeat, report<br/>Campaign: leases, change sets, integration"]
    I["9. Verify<br/>Owner: verify evidence, approve work"]
    J{"10. Requirement changes?"}
    K["New revision, approve, impact analysis,<br/>lock vN+1, record rebase decisions"]
    L["Next slice or release"]

    A --> B --> C --> D --> E --> F
    F -- "no: keep designing" --> D
    F -- yes --> G --> H --> I --> J
    J -- yes --> K --> H
    J -- no --> L
    L -.-> D
```

### Step by step

| # | Stage | Who | Where in Studio | Tool or action | Gate that keeps it safe |
| --- | --- | --- | --- | --- | --- |
| 1 | Set up | Owner | Agents, Access / MCP, Specifications | Create project, issue keys, grant capabilities, approve specification decisions | Grants take effect only when an Owner approves them |
| 2 | First plan | Planning agent, then Owner | Plan review | `propose_initial_plan`, then approve all or selected items | Nothing exists in the project until approved |
| 3 | Review the design | Owner | Knowledge | Approve each revision | Only a person can approve |
| 4 | Grow the design | Planning agent, then Owner | Plan outline | `propose_plan_expansion`, review the draft item, accept. `propose_relations` connects it, decided under Relations | The parent must be approved, and the proposer cannot accept its own proposal |
| 5 | Define the work | Planning agent, then Owner | Work | `propose_work_item`, then Create work item | Not claimable until a person creates it. It is pinned to the approved revision |
| 6 | Decide to lock | Owner | Plan versions | Read the lock preview | The lock is refused while any outline item is unapproved |
| 7 | Lock a slice | Owner | Plan versions | Lock baseline | Owner or Admin only. Minor or major; the preview says what happens to running work |
| 8 | Build | Execution agents | Work, Coordination | `claim_next_ready_work_item` (comes with its bundle), `heartbeat_work_item`, `report_work_item`; campaign leases and change sets | A claim is exclusive. Overruns escalate to take-over or to a person |
| 9 | Verify | Owner, then a second reviewer | Work, Evidence | Under "Needs a person": check finished work or send it back, then someone else approves it | An agent's Completed is only a claim, and whoever built or checked the work cannot approve it. An Owner can let one person check and approve in a project's settings |
| 10 | Change | Owner and agents | Knowledge, Plan versions | New revision, approve, impact analysis, new lock, rebase decisions | Only work the change reaches waits, see section 3 |

### A claim, in detail

```mermaid
sequenceDiagram
    participant W as Execution agent
    participant D as DevWeave
    participant O as Owner
    W->>D: claim_next_ready_work_item (estimate min and max)
    D-->>W: next ready item, claimed to you alone
    loop while working
        W->>D: heartbeat_work_item (note, optional more time)
    end
    alt finished
        W->>D: report_work_item Completed
        D-->>O: awaiting verification
        O->>D: verify and approve
    else cannot finish
        W->>D: release_work_item (reason)
        D-->>W: item returns to the pool
    else overran badly
        D-->>W: next heartbeat refused (claim taken over)
        Note over W: stop, do not report or release
    end
```

A work item is ready when it is not started and every item it depends on is Completed. If two agents ask at once, each is
handed a different item.

## 3. When to lock, and how much

Locking captures the whole outline: the current approved revision of every item attached to it. It is all-or-nothing.
There is no way to lock one branch of the outline.

- **You can keep designing after a lock.** New items, revisions and proposals do not change the locked version. They
  become part of the plan only at the next lock.
- **Work a new version does not reach goes on as it is**, in the same campaign and with the same leases. The preview says
  what happens to each piece of running work:

  | Running work | Minor (1.0 to 1.1) | Major (1.1 to 2.0) |
  | --- | --- | --- |
  | Builds a requirement that changed | Pauses until its agent has read the new text | Stops until you decide |
  | Builds something that is no longer in the plan | Stops until you decide | Stops until you decide |
  | Depends on something that changed | Goes on, and its agent is asked to check | Stops until you decide |
  | Does not say what it builds | Goes on, and its agent is asked to check | Stops until you decide |
  | Waits for work that stops | Goes on | Stops until you decide |
  | Anything else | Goes on | Goes on |

  A change reaches what depends on it, never what it depends on itself. In a minor version, something new reaches no running
  work. Finished work whose requirement changed has to be checked again, in both.
- **Lock in slices.** Settle the first slice well, lock it, build it, then lock a larger version. A slice that
  only adds is a minor version, and stops nothing.

### Going modular

- Keep unfinished parts out of the outline. An unattached draft or an unaccepted proposal is neither locked nor
  blocking the lock. Accepting an expansion attaches it, and after that it must be approved before the next lock.
- Use a separate project for a module that is truly independent. That gives it its own baseline and campaigns, and it
  is the only complete isolation.
- Work items do not depend on a lock. Agents can keep claiming accepted work while you design the next module.

### Lock checklist

1. Every outline item has an approved revision (DevWeave enforces this).
2. The decisions that are expensive to reverse are settled: architecture, provider boundaries, data and security.
3. Each requirement has acceptance criteria an agent can check.
4. Work is split into pieces an agent can finish in a sitting, with explicit dependencies.
5. The specification topics the work touches have approved decisions.
6. The Overview "Awaiting your review" panel has no plan, knowledge or work proposals waiting.

If you would rewrite a decision after seeing the first result, do not lock that part yet.

## 4. Common mistakes

| Mistake | What happens | Do this instead |
| --- | --- | --- |
| Locking everything at once | A late change forces rebase decisions across every campaign | Lock a small first slice |
| Editing an approved item in place | Not possible: a change is a new revision that needs approval again | Add a revision and approve it |
| Treating an agent's Completed as done | Work is reported but not verified | Verify and approve it |
| Work items that are too big | They overrun their estimate and get taken over | Aim for 1 to 4 hours with checkable acceptance |
| Giving every agent every grant | You cannot tell planners from builders | Planners get write access, builders get execute access |
| Forgetting that campaigns and work items are different | Confusion about what the loop claims | The claim loop uses work items. Campaigns use work packages, leases and change sets |

See also: [the rules of the control plane](control-plane-rules.md), and the [agent guide](agent-guide.md) for the MCP
tools agents use at each step.
