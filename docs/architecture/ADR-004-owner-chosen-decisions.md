# ADR-004: The owner chooses which decisions the design agent makes

Status: Proposed. Nothing in it is built, and nothing is switched on until it is accepted.  
Date: 2026-12-11  
Deciders: Product Owner and Architecture. DEVW-ARCH-001 §4.1 requires both, because this changes approval authority.  
Review date: 2027-03-10, or after the first project has used it for four weeks, whichever comes first.  
Serves: the control-plane rules 1, 2, 3, 9, 10, 11 and 14 ([control-plane-rules.md](../control-plane-rules.md)). Which
version it belongs to is question 1 below.

## Context

Today a person makes every decision in DevWeave. After the first plan is approved, each new design item, relation and piece
of work waits for its own click, and so do the plan lock and the campaign. A feature with four design items and six pieces of
work needs about 16 decisions before anybody builds it. The owner wants to set the intent, follow along, and be asked only
what they chose to be asked.

The SRS leaves room for this, with conditions:

- §16.9: autonomous approval "shall be explicitly enabled, narrowly scoped and audited".
- §10.4: what an agent produces stays proposed unless a narrow policy says otherwise, and high-impact approvals,
  permissions, release gates and steps that affect production need a person.

The rules are locked. This ADR says how DevWeave keeps them.

## Decision

1. **The intent is one record per project.** It holds the goals, what the product must and must never do, and the limits:
   technology, cost, time and data. Only an Owner approves a version of it. Every decision names the version it was made
   under.
2. **A project has at most one design agent.** An Owner names it and can replace it at any time. It is a registered agent
   with its own permissions, and being named gives it no permission it did not have. The DevWeave assistant cannot be named.
3. **Each kind of decision has a setting: Ask me first, or Go ahead and tell me.** Only an Owner changes it, with a reason.
   Every change is a new version and is on record. Every project, old or new, starts with all of them on Ask me first.
4. **Seven kinds can be set to Go ahead,** the ones in the table of rule 3:

   | Kind | Suggested |
   | --- | --- |
   | Lock the first plan version | Ask me first |
   | Approve a design item or a relation | Go ahead and tell me |
   | Create, reorder or cancel work | Go ahead and tell me |
   | Lock a later plan version | Go ahead and tell me |
   | Start or stop building a locked plan, or let older work go on | Go ahead and tell me |
   | Accept finished work | Go ahead and tell me |
   | Accept an integration | Go ahead and tell me |

   Everything under "Always asked" in rule 3 stays with a person. It has no setting, so nobody can switch it on by mistake.
5. **DevWeave checks each decision before it counts, in one place for every route.** All of these must hold, or the decision
   becomes a question to the owner:
   - the agent is the project's design agent, and is neither stopped nor without its key or permission;
   - this kind is on Go ahead, and the freedom has not stopped (point 8);
   - the decision names the goal it serves, and that goal is in the intent that applies now;
   - the agent can see everything the decision is about;
   - the check that rule 9 asks for was done by somebody else: a different agent, or a person;
   - it was made against what is current, not against something that changed since.
6. **DevWeave cannot judge by itself whether something fits the intent.** It checks what it can count, such as the cost
   limit, the dates and whether a goal is named. Whether the content fits is judged by the second reader of point 5, who
   records the answer and the reason. If that reader is unsure, the owner is asked.
7. **Every decision without the owner is marked as such.** It shows "Decided by the design agent", never "Approved by" a
   person. The record holds who decided, when, the goal, the reason, the second reader, and the versions of the intent and of
   the setting that allowed it.
8. **The freedom stops by itself.** New decisions are Ask me first again when the intent changes, when a limit is reached, or
   when three checks in a row fail. An Owner gives it back, with a reason.
9. **A decision can be taken back** by an Owner or Admin. Work that came from it stops, the plan gets a new version without
   it, and the old one stays on record. What was already merged on GitHub stays merged: DevWeave says which commits those are,
   and a person or a new piece of work undoes them.
10. **The owner sees it in one place:** what was decided without them and why, what waits for their answer, and what is late,
    failing or moving away from the intent. Ordinary progress is a daily summary. Leaving the intent is told at once.
11. **This changes one line of ADR-003.** Its "integration decisions become people only" becomes "people, or the design agent
    where an Owner chose so". The check of point 5 is then what authorizes the step (DEVW-ARCH-001 §5.2). DevWeave still never
    merges anything on GitHub.

## What has to be true before it is switched on

| Condition | Why |
| --- | --- |
| People sign in through an identity provider (TEN-007) | An Owner's choice is worth as much as the certainty that it was the Owner |
| Agents build only the locked plan (rule 5) | Every piece of work then traces back to a decision |
| At least two agents, or an agent and a person, work on the project | The second reader must be somebody else |
| The stop button, the records and the limit on leases work in that project | They are what the owner relies on instead of approving |

DevWeave checks these itself and shows which one is missing. Until all hold, the settings can be read and not changed.

## Rejected alternatives

- **Keep every approval.** Safe, and what exists now. It makes the owner the slowest part of every project, and people who
  approve sixteen things in a row stop reading them.
- **One switch for everything.** Simpler. It is not "narrowly scoped", and an owner who trusts an agent with the order of work
  would also hand it the integrations.
- **Approve by itself after a waiting time.** Rule 3 says that silence is never a yes.
- **Let DevWeave's own assistant decide.** It would set the rules and act on them at once. It explains and prepares.
- **Trust a score that an agent gives its own decision.** An agent that is wrong can be sure of itself.
- **Let the agent that builds also accept its work.** Rule 9 forbids it, for people too.

## Consequences

- An owner who takes the suggested settings is asked about the intent, the first plan, and what is always asked.
- A project needs a second agent or a person as reader. That costs time and money for each decision.
- Mistakes are found later than they would be by an owner who reads everything. Taking back, the summary and the automatic
  stop limit what they cost.
- Reports and exports must tell decisions by people from decisions by the agent.
- Admins keep what they can decide today. They do not change the intent, the design agent or the settings.

## Security and privacy impact

- The design agent's key becomes worth more to steal. It stays limited to one project, can be stopped at once, and can never
  give permissions, share the project or release.
- Text inside a project may try to talk the agent into a decision. What such text says never counts as a goal, a setting or
  a second reading: those are records that DevWeave reads itself.
- Two agents that run on the same model can make the same mistake. The record names the model of both, when it is known, and
  the owner can ask for a different one.
- No code, diffs or secrets are added. Reasons are scanned before they are stored, like every other text.

## Operational impact

- New records: the intent, the design agent, the settings, the decisions and the second readings. All belong to a project and
  follow its isolation rules.
- The daily summary needs a scheduled job, and "told at once" needs a channel outside Studio. Until there is one, both are
  shown in Studio only.

## Migration strategy

Each step can be delivered and used by itself.

1. **The intent,** with its versions and approval. Nothing is decided differently.
2. **The design agent and the settings,** all on Ask me first. The design agent's recommendation and the second reading are
   shown next to each question. Nothing is decided differently.
3. **The page that shows whether work goes as intended,** and taking a decision back.
4. **Go ahead and tell me,** one kind at a time, in the order of what is easiest to take back: relations and design items,
   then work, then later plan versions and campaigns, then finished work, then integrations.

Existing projects change nothing until an Owner does. Going back is setting every kind to Ask me first.

## Questions for the deciders

1. **Which version?** R1-D is still open, and the version policy allows one increment at a time. Recommended: steps 1 to 3
   are delivered beside R1, as the design catalogue is, and step 4 waits until R1-D is recorded closed.
2. **Three failed checks in a row (point 8): is that the right number?** Recommended: start with three for every project and
   review it at the review date.
3. **May an Admin take back a decision of the design agent?** Rule 11 says yes, and this document follows it. Saying no would
   change the rules.
