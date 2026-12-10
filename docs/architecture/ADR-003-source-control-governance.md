# ADR-003: Owner-chosen control over how agents use GitHub

Status: Accepted for phases 2 and 3 on 2026-12-11, by the project owner as Product Owner and Architecture. Phase 4
(push access, R2) is not accepted yet; it waits until R1 is recorded closed.  
Date: 2026-12-10  
Deciders: Product Owner and Architecture. DEVW-ARCH-001 §4.1 requires both, because this changes approval authority.  
Review date: when R1-D is recorded closed, or 2027-03-10, whichever comes first.  
Serves: R1-D integration queue and backlog B3. Push access through DevWeave is R2.  
Detail: [docs/proposals/source-control-governance.md](../proposals/source-control-governance.md)

## Context

A DevWeave project points at its repository through codebase targets, as identity only: owner/name, branch and
commit SHA. Agents clone, push and open pull requests with their own GitHub access. DevWeave learns only what an
agent reports:

- change sets are self-reported and unchecked;
- the integration queue's "Merged" stage is a typed note;
- nothing ties a push to a lease or a scope.

The repository link is also spread over Overview, Coordination, Plan review and Live. Change sets and the
integration queue have no screen.

The SRS already expects more:

- Protected branches are updated only through repository policy and the integration queue when the campaign
  requires controlled integration (MCO-BR-08).
- Self-report does not establish integration (MCO-BR-09).
- Only an authorized integration principal advances merge state (DEVW-ARCH-001 §5.2).

Backlog B3 asks for the first real GitHub adapter with a protected integration queue, references only.

## Decision

1. **The coordination plane governs agents' use of GitHub through optional controls.** Each control is Off, Watch
   (detect and report, never block) or Enforce (blocked by GitHub branch rules or by DevWeave's required
   `devweave/coordination` check). A project Owner or Admin sets them per project. The merge controls can also be set
   per campaign. Every change is versioned and audited with a reason.
2. **A floor of rules is never optional:**
   - no code, diffs or blobs;
   - content policy on everything GitHub sends;
   - signed, de-duplicated webhooks;
   - audit;
   - tenant and project isolation;
   - only people or the integration principal advance merge state;
   - a warning whenever a target branch is unprotected.
3. **DevWeave takes only allowlisted metadata.** It takes repository identity, branches, commit ids, pull-request
   numbers and states, review state, check ids and merge results. Changed paths and pull-request titles are taken
   only when the owner allows them for that repository, and they are scanned before storing. Commit messages, bodies,
   comments, file contents, diffs and blobs are never taken.
4. **GitHub connections are entries in the integration registry** (INT-001 to INT-008), with credential references
   to a vault. Repository references (PRJ-005) stay. Neither is replaced.
5. **One Studio page, Source control, holds every source-control view and action.** Other pages show at most a
   read-only status that links to it.
6. **The DevWeave GitHub App may not read code.** It gets Checks (write), Pull requests (read) and Metadata (read), and
   never Contents. Decided by the project owner on 2026-12-11. So pushes keep coming through each repository's webhook,
   and no control checks whether a branch contains the pinned commit, because GitHub answers that only to an app that
   may read code.
7. **DevWeave handing out push access waits for R2.** In customer-managed execution the customer controls
   repository permission (DEVW-ARCH-001 §13.2).

## Rejected alternatives

- **Keep references only, with no governance.** This leaves MCO-BR-08 and MCO-BR-09 unenforced and change sets
  unverified.
- **Mandatory enforcement for every project.** Owners asked for optional controls. Some repositories cannot use
  rulesets: private repositories on GitHub Free.
- **DevWeave hands out push access in R1.** This takes repository permission away from the customer in
  customer-managed execution. It needs a secret broker, and that belongs to managed execution in R2.
- **Read diffs to check scope, and throw them away.** A GitHub adapter that fetches diffs is on the R2 list, and
  diffs would still pass through DevWeave. Push events already carry changed paths.
- **A separate repository model beside the integration registry.** It would duplicate INT-001 to INT-008, which
  are already recorded as passing.

## Consequences

- **Integration decisions:** they become people only (or the integration principal). Agents can queue an
  integration but no longer decide one.
- **Agent pointers:** a pointer an agent registers may wait for an owner (control I on Enforce).
- **Self-report:** change sets and the Merged stage can come from GitHub instead of the agent's word.
- **Pages that change:** Coordination, Overview, Plan review, Settings and Live lose their source-control panels,
  and gain links to Source control.
- **`feat/github-events`:** it must scan pull-request titles, and must store its webhook secrets by vault
  reference (or carry a waiver) before it merges.

## Security and privacy impact

- No code enters DevWeave. Comparisons use status and counts only, never diff-bearing APIs.
- More GitHub-originated text (titles) is stored. It passes the content policy and is shown to agents as data, not
  instructions.
- New secrets (webhook secrets now, an app private key in phase 3) live in a vault, held by reference.
- Each webhook is checked against its own registry entry's secret. App installations bind to a tenant only through
  a signed install callback.

## Operational impact

- A vault is needed for webhook secrets and the app key.
- Phase 3 needs a DevWeave GitHub App, registered and kept by operations.
- Owners must add branch rules on GitHub to Enforce. Studio checks that they exist.
- Webhook delivery problems show only as "last heard" until INT-005 in R2.

## Migration strategy

1. **Phase 1:** move existing screens to the Source control page and link connections to the registry. No
   behaviour changes, apart from the two authority fixes: `decide` becomes people only, and integration connect,
   rotate and disconnect become Owner and Admin only.
2. **Phase 2:** existing projects start with every control Off. Nothing changes for them until an owner chooses.
3. **Existing codebase targets:** they become `Accepted`, and the newest one per repository becomes primary.
4. **Webhook secrets on `feat/github-events`:** if any are stored before the vault exists, they are re-issued into
   the vault, and owners paste the new secret into GitHub once.
