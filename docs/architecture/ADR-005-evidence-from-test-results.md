# ADR-005: Test results as evidence, shown beside the work

Status: Proposed. Nothing in it is built.  
Date: 2026-12-12  
Deciders: Product Owner and Architecture.  
Review date: 2027-03-10, or after the first project has used it for four weeks, whichever comes first.  
Serves: control-plane rules 8 and 9 ([control-plane-rules.md](../control-plane-rules.md)); SRS PRO-005 and PRO-006.

## Context

An agent's report that work is finished is a claim. DevWeave can already record evidence for a claim against a criterion at
one revision, let a person accept or refuse it, and stop counting it when the criterion changes. It can also store files with
a checksum. What is missing is the way in and the place to look:

- only a person can record evidence today, and an agent has no tool for it, so there is little to review;
- a person checking a piece of work does not see its criteria and their proof together;
- the test results GitHub reports for a pull request are shown, but are not connected to any evidence.

The owner decided: evidence is **shown, not required**; the kind that matters is the **test result**; a result from GitHub is an
**additional confirmation**; and this is written down before anything is built.

## Decision

1. **Evidence never blocks.** Approving work, accepting an integration and locking a plan work as they do today, with or
   without evidence. A screen says plainly how much of the work has accepted proof and how much has none. It does not say
   that something is proven when it is not. Making evidence required would be a new decision.
2. **The first kind is the test result.** It records what was run, how many tests passed, failed and were skipped, the commit
   it ran on, a link to the run when there is one, and optionally the report file, stored with its checksum. It holds no source
   code and no secrets; the content checks that apply to what agents write apply here too. Other kinds can come later.
3. **An agent records, a person accepts.** A new agent tool records a test result for a criterion of work the agent holds.
   It is unreviewed until a person accepts or refuses it. An agent has no way to accept evidence, and whoever built the work
   does not accept the evidence for it.
4. **GitHub adds a confirmation, never an acceptance.** When DevWeave has a check result for the same commit from a connected
   repository, it shows it beside the recorded result: "GitHub agrees: passed", "GitHub says: failed", or "GitHub has not
   reported". A disagreement is shown in full. A person still accepts. DevWeave states only what it was told, and says so when
   it cannot tell.
5. **Proof is shown where the work is checked.** The work page has a part named Proof: each criterion, the results recorded
   for it, their state, and what GitHub said, with accept and refuse there. The list of evidence to review on Today leads to it.
6. **Old proof is visible.** When a criterion gets a new revision, its accepted results stay on record, marked as for an older
   text, and count as no proof until a new result is accepted.
7. **Nothing already recorded changes.** The existing records, review states and verification rule stay as they are.

## Not decided here

- Requiring evidence before approval.
- Screenshots, logs or written statements as further kinds.
- Running tests inside DevWeave. DevWeave records results; it does not execute anything.

## To settle before building

1. **The GitHub confirmation.** Point 4 reads "additional confirmation" as: shown beside the result, never accepting it. Is
   that what was meant?
2. **Who accepts.** Today an Owner or Admin reviews evidence. Keep it that way, or let any member who did not build the work
   accept a test result?
3. **What a criterion is.** An acceptance criterion item linked to the work, or any approved item the work builds? A project
   without separate criterion items would otherwise have nothing to attach proof to.
4. **The claim behind a report.** Evidence belongs to a claim record. A report of a piece of work has to create or use one;
   how is to be designed with the tool.

## Order of building, once accepted

1. The agent tool and the test result record, with the rule that says when to use it in the agent instructions.
2. The Proof part of the work page and the count of work with and without proof.
3. The GitHub confirmation, using the check results DevWeave already receives.
4. The list of proof that is for an older text.

Each step is usable without the ones after it.

## Consequences

Owners see which finished work has proof without being stopped by it. Agents gain one more thing to do on each piece of work, so
the tool must be cheap to use and its absence visible but harmless. A test result is still what somebody says was run; only the
GitHub confirmation is independent of the agent, and only for repositories that are connected.
