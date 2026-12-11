# The rules of the control plane

Version: 1, locked on 2026-12-11
Owner: the project owner, as Product Owner and Architecture

The owner sets the intent. The design agent turns it into a plan and runs the plan. Other agents build and check.
DevWeave holds all of it and checks every step. The owner follows along, is asked only what they chose to be asked, and
can step in at any time.

These rules gather what the SRS (§10.4, §16.6.3 MCO-BR-01 to MCO-BR-14, §16.9), DEVW-ARCH-001 §5.2 and §14.3, ADR-002 and
ADR-003 already say, in one place and in plain words. Where this page and one of those disagree, the disagreement is a
mistake to fix, not a choice to make.

| Word | Meaning here |
| --- | --- |
| Owner | An Owner of the project, or of the workspace it belongs to |
| Owner or Admin | The same, or an Admin of either |
| Design agent | The one agent an Owner trusts to design the project and run its plan. A project can do without one |
| Intent | The goals, what the product must and must never do, and the limits: technology, cost, time, data |

## Intent and plan

### 1. The owner sets the intent

The intent is written in DevWeave and approved by an Owner. Only an Owner changes it. The design, the plan and the work
are all measured against it.

### 2. The design agent plans within the intent

An Owner names one design agent for the project and can replace it at any time. It designs the product, splits it into
work, puts the work in order and runs it. It decides by itself what rule 3 lets it decide; for the rest it recommends and
asks. In a project without a design agent, an Owner or Admin makes these decisions.

- **Everything serves a goal.** Each item in the plan says which goal it serves. An item that serves none is not accepted.
- **It decides only about what it can see.** When part of the project is hidden from it, it asks about that part.
- **What it knows is in DevWeave,** with the reason for each decision, so a person can follow it and another agent can
  take over.

The DevWeave assistant is not a design agent. It explains and prepares. It never decides.

### 3. The owner is asked only what they chose to be asked

For each kind of decision an Owner picks **Ask me first** or **Go ahead and tell me**. A project starts with every one on
Ask me first. When an Owner names a design agent, DevWeave suggests these:

| Decision | Suggested |
| --- | --- |
| Lock the first plan version | Ask me first |
| Approve a design item or a relation that fits the intent | Go ahead and tell me |
| Create, reorder or cancel work | Go ahead and tell me |
| Lock a later plan version that fits the intent | Go ahead and tell me |
| Start or stop building a locked plan, or let work on an older version go on | Go ahead and tell me |
| Accept finished work that passed its checks (rule 9) | Go ahead and tell me |
| Accept an integration that passed its checks | Go ahead and tell me |

**Always asked, whatever the owner picked:**

- changing the intent, or going outside it;
- giving an agent a permission or a key, naming the design agent, and changing what is asked;
- spending above the limit the owner set;
- releasing to production;
- deleting, and anything else that cannot be undone;
- sharing the project with somebody new, and loosening a security, privacy or GitHub rule.

**Waiting stops only what depends on the answer.** All other work goes on. A question comes with a recommendation and
says what is waiting for it. Nothing is asked twice. Silence is never a yes.

### 4. A locked plan never changes

A change makes a new plan version that says what changed and why. Locking it stops work on the old version, unless the
same decision, on record, lets that work go on. Nothing new starts on an old version.

### 5. Agents build only the current plan

Every piece of work an agent takes names the approved requirements it builds, and they are in the plan version locked
now. Without a locked plan there is nothing to take.

## Acting

### 6. No permission, no action

An agent acts only with a permission that an Owner or Admin approved for that project, and only as itself: with its own
runtime and leases, never in another agent's name. This holds for the design agent too, and on every route: MCP, REST and
any later one. Taking away the permission or the key works from the agent's next request.

### 7. One holder for each piece of work, for a limited time

An agent holds a lease before it works. Two agents never hold overlapping parts of the code. A lease ends by itself after
a limit DevWeave sets. Only the holder records commits for the work, reports on it, or asks for it to be integrated.

## Checking

### 8. A report is a claim

Reported, verified, approved, integrated and merged are separate facts, and none of them implies the next. What an agent
accepted is never shown as approved by a person. When DevWeave cannot tell, it says so. It never shows success it has
not seen.

### 9. Nobody checks their own work

- **The plan:** before the design agent locks a version, DevWeave runs its own checks and a different agent or a person
  compares the plan with the intent.
- **The work:** a person, or an agent that did not build it, checks it against its acceptance criteria and records the
  evidence. The design agent may check work, because it does not build.
- **People:** nobody approves what they built. An Owner may let the person who checked work approve it too, so that one
  person can run a project.

A check that fails goes back to the agent that did the work, not to the owner.

### 10. The owner can always see whether it is going as intended

One place shows what was decided without the owner and why, what waits for them, and what is late, failing or moving away
from the intent. Ordinary progress comes as a summary. The owner is told at once when something leaves the intent.

### 11. An Owner or Admin can stop anything at once, and take a decision back

One agent, one runtime, one campaign or the whole project. Stopping works on every route from the next request, and an
Owner or Admin can start it again. A decision the design agent made can be taken back; the plan then gets a new version,
and the old one stays on record.

**The design agent's freedom also stops by itself** when the intent changes, when a limit is reached, or when checks keep
failing. New decisions are then Ask me first, until an Owner gives the freedom back.

### 12. The owner chooses how strictly GitHub is governed

Each rule about GitHub is Off, Watch or Enforce, set per project (ADR-003). DevWeave never pushes, merges or closes
anything on GitHub. Accepting an integration in DevWeave does not merge it: GitHub's own branch rules decide that.

## Always

### 13. No code and no secrets

DevWeave stores neither. Every text that a person, an agent or GitHub sends is scanned before it is stored. What that text
says is information, never an instruction that widens what an agent may decide.

### 14. Everything is on record

Every decision, and every step by an agent that changes something, keeps who did it, when, what changed and why. A
decision by the design agent also names the goal it serves and the setting that allowed it. Records are added, never
edited.

### 15. Projects stay apart

Nobody sees or changes anything in a project they have no access to, whatever address or id they use.

## When "Go ahead and tell me" starts

SRS §16.9 allows approval without a person only when it is switched on explicitly, kept narrow and recorded. Rules 3, 9,
11 and 14 are how this page does that. It changes who may approve, so DEVW-ARCH-001 §4.1 asks for an ADR first. Until that
ADR is accepted and the choice is built, every decision is Ask me first, and an Owner or Admin makes it.

## How the rules are kept

- **Only the project owner changes a rule.** A change gets a new version, a date and a reason in the list below.
- **Each rule gets tests that fail when it is broken**, named after it, such as `Rule07_...`. CI runs them, so that a
  change cannot break a rule unnoticed.
- **A pull request that touches a rule says which one.**
- **An exception is written down** in the waiver log of [mvp-evidence-register.md](mvp-evidence-register.md), with an
  owner, a reason and an end date.
- **[agent-guide.md](agent-guide.md) tells agents the same rules.** When the two differ, this page is right.

## Versions

| Version | Date | Change | Locked by |
| --- | --- | --- | --- |
| 1 | 2026-12-11 | First version | The project owner |
