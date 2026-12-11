# Proposal: owner-chosen control over how agents use GitHub

Status: phases 2 and 3 accepted 2026-12-11 (ADR-003), some decisions open · Date: 2026-12-10  
Serves: R1-D integration queue and backlog B3 (phases 1–3). Phase 4 is R2.  
Approval: recorded as [ADR-003](../architecture/ADR-003-source-control-governance.md). It changes approval authority,
so it needs Product Owner and Architecture approval before phases 2–4 (DEVW-ARCH-001 §4.1).

## 1. Summary

Today DevWeave only *points at* a repository. Agents clone, push and open pull requests with their own GitHub access,
whenever and wherever they like. DevWeave learns only what an agent chooses to report. The unmerged branch
`feat/github-events` adds signed webhooks, so people can see pull requests and test results next to the work. It still
does not govern anything.

This proposal lets the coordination plane govern how agents push code, **one control at a time, chosen by the project
owner**. Every control has up to three modes:

- **Off.** DevWeave does nothing.
- **Watch.** DevWeave checks every push and pull request, and shows and reports what breaks the rule. It never blocks.
- **Enforce.** GitHub or DevWeave stops the push, or stops the merge.

An owner can start with everything on Watch to see how agents behave, then enforce only what matters for that project.

**Everything to do with source control is seen and done on one new Studio page, Source control.** Today the
repository link is spread over Overview, Coordination, Plan review and Live, and parts of it (change sets, the
integration queue) have no screen at all. Section 5 lists every item and where it goes.

Proposed decisions (section 12 lists what is still open):

- **One page.** Every source-control view and action is on the Source control page. Another page may show, at
  most, a read-only status (for example "PR #42 · tests pass") that links to the right place on Source control. No
  other page registers, edits, approves or decides anything about repositories, commits, branches, pull requests or
  integration.
- **Controls are optional; the policy floor is not.** The rules in section 2.2 always apply, whatever the owner
  chooses.
- **Where controls are set.** A project Owner or Admin sets them per project, and every change is versioned and
  audited with a reason. The merge controls F and G can also be set per campaign, with the project's setting as the
  default.
- **How Watch and Enforce act.** Watch never blocks anything. Enforce works only through GitHub's own branch rules
  or DevWeave's required check. Push access handed out by DevWeave waits for R2.
- **No code enters DevWeave.** It takes only the data in section 3, never file contents, diffs or blobs.
- **Agents always know the rules in force.** They are told when they take work, and they can ask at any time.

## 2. The policy this must keep

### 2.1 Rules it is built on

| Rule | Source | What it means here |
| --- | --- | --- |
| No source code, diffs or patches are stored, indexed, put in events or audited | SRS §1.3.2, §1.5; DEVW-ARCH-001 AD-11 | DevWeave takes only the data in section 3 |
| No GitHub adapter that fetches blobs or diffs before R2 | `docs/version-policy.md` (R2 list) | No compare, commit or pull-request-files API, even if the result is thrown away |
| Only allowlisted metadata; changed paths only "where permitted"; only approved metadata is synchronized | SRS source-code-host interface; INT-007 | The owner allows changed paths and pull-request titles per repository (section 3) |
| An integration registry with provider, tenant, scope, credential reference and state; signed, de-duplicated inbound events; disconnect and rotation | INT-001 to INT-004, INT-008 (MVP, recorded *pass*) | Each GitHub connection is an entry in that registry; nothing is retired |
| Typed external references on a project | PRJ-005, PRJ-006 (MVP, recorded *pass*) | Repository references stay and show on the page |
| Every ingress path, webhooks included, applies the same content policy | SRS content policy; DEVW-ARCH-001 §15.2 | Everything GitHub sends is scanned before it is stored |
| Repository text is untrusted input | DEVW-ARCH-001 §15.2 | GitHub text shown to agents is marked as data, not instructions |
| Secrets live in a vault and are held by reference | INT-001; DEVW-ARCH-001 §13.3, §18.2 | Credential references, not secrets in Postgres |
| Only the integration governance service or an authorized integration principal advances merge state | DEVW-ARCH-001 §5.2; SRS `IntegrationQueueItem` | Agents never decide an integration |
| Self-report does not establish integration | MCO-BR-09 | Merged and Verified come from a person or from GitHub, never from an agent |
| Protected branches are updated only through repository policy and the integration queue when the campaign requires controlled integration | MCO-BR-08 | Merge controls can be set per campaign |
| In customer-managed execution the customer controls repository permission | DEVW-ARCH-001 §13.2 | DevWeave handing out push access is R2 |
| Health, last sync, retries and dead-letter screens | INT-005 (Should, R2) | The page shows only "last heard" until R2 |
| A change to approval authority needs an ADR approved by the Product Owner and Architecture | DEVW-ARCH-001 §4.1 | ADR-003 |
| A pull request names the version it serves; no R2 behaviour while R1-D is open | `docs/version-policy.md` | Phases 1–3 name R1-D and B3; phase 4 waits |

### 2.2 The floor: always on, never an owner choice

1. **No code.** No source code, diffs or blobs are fetched or stored.
2. **Content policy.** Everything GitHub sends passes the content policy before it is stored.
3. **Webhooks.** They are signature-checked and de-duplicated by delivery id.
4. **Audit.** Every control change, pointer acceptance, integration decision and stage is recorded.
5. **Isolation.** Tenant and project isolation (row-level security and agent grants) applies to every route and event.
6. **Integration authority.** An agent's own report never counts as merged. Only a person, or the integration
   principal, records Reviewed, Tested, Merged and Verified, and accepts or rejects an integration.
7. **Unprotected branches.** Studio warns whenever a campaign's target branch is not protected on GitHub.

## 3. The data DevWeave takes from GitHub

| Data | Taken? |
| --- | --- |
| Repository identity, default and protected branches | Always |
| Commit ids and branch names | Always |
| Pull-request numbers, state, review state, check and run ids, merge result and merge commit | Always |
| Changed paths, from push events only | Only when the owner allows it for that repository. Controls C and E need it |
| Pull-request titles | Only when the owner allows it. Otherwise work is matched by branch name only. Scanned before storing |
| Commit messages, pull-request bodies, comments | Never |
| File contents, diffs, patches, blobs | Never (R2 list; SRS §1.3.2) |

What the owner allows for each repository is kept as that integration entry's allowed metadata fields (INT-007), so
the existing allowlist and quarantine apply.

## 4. What GitHub lets a control plane do

github.com has no server-side hook that can refuse one push as it happens (that exists only on GitHub Enterprise
Server). So DevWeave has these ways to govern:

| Lever | What it does | Needs | Release |
| --- | --- | --- | --- |
| Watching | Push, pull request and check events tell DevWeave what happened | A webhook (as on `feat/github-events`) or the DevWeave GitHub App | R1-D |
| Branch rules | GitHub refuses pushes to branches an agent may not touch, and refuses merges without a pull request, a review or a passing check | GitHub rulesets. Private repositories need GitHub Pro, Team or Enterprise | R1-D |
| Required check | DevWeave posts a `devweave/coordination` check, and the branch rules require it to pass before a merge | The DevWeave GitHub App (it posts check runs) | R1-D |
| Push access | Agents have no GitHub write access of their own. DevWeave gives a one-hour token for one repository, only while the agent holds a live lease | The DevWeave GitHub App, its key in a vault, and a secret broker | R2 |

### The controls

| # | Control | Watch | Enforce | Enforce needs |
| --- | --- | --- | --- | --- |
| A | **Push to the lease's branch.** Each lease works on its own branch, `devweave/<work key>-<start of the lease's id>`, for example `devweave/W-12-1f3a9c2e` (MCO-BR-07). Not the fence: anybody can read a branch name, and the fence is what lets a holder renew | Flags agent pushes and pull requests from any other branch | GitHub branch rules let agents create and update only `devweave/**`. People keep full access | Rulesets. Agents' GitHub accounts must not be repository admins |
| B | **Push only while holding a live lease** | Flags a push to a lease branch after its lease expired, was released or was stopped | No live lease, no token (control H) | Control H, so R2 |
| C | **Stay inside the lease's scope.** Changed paths must sit inside the lease's `resourceScope` | Flags each push that changes paths outside it | The merge check fails until the out-of-scope changes are gone | Changed paths allowed, and control F |
| D | **Start from the pinned commit.** The branch must contain the campaign's pinned commit. **Left out** (decided 2026-12-11): GitHub answers this only to an app that may read code | — | — | — |
| E | **Take change sets from GitHub** | DevWeave records a change set from every push and marks any agent-reported one that does not match. "Enforce" does not apply | — | Changed paths allowed |
| F | **Merge only with DevWeave's check.** Set per campaign; the project's setting is the default (MCO-BR-08) | DevWeave posts the check as *neutral*, with its findings, so it never blocks | DevWeave posts pass or fail, and the owner makes the check required on the target branch. It passes only when the work is still on the current plan, its work report says Succeeded, its integration request was accepted by a person, and every Enforce control above holds | The DevWeave GitHub App, plus a ruleset requiring the check |
| G | **A person reviews before merge.** Set per campaign, like F | Shows whether the target branch requires an approving review | DevWeave's check also waits for an approving review by a person, not an agent | Control F |
| H | **Push access through DevWeave** (R2) | — (On or Off) | Agents ask for access with `request_push_access`. DevWeave checks the lease, its fence, the runtime's owner, the grant, the plan and the kill switch, then gives a token for that one repository. It renews only while the lease is kept alive. A kill switch or a lost lease revokes it | R2. The DevWeave GitHub App, its key in a vault, a secret broker, and agents' own GitHub write access removed |
| I | **Agents add repository pointers.** An agent registers one with `register_codebase_target` or in a plan proposal's `codebaseTargets`. Off means they are added at once, as today | They are added at once and flagged on Source control for the owner to see | They wait on Source control as *proposed* until an Owner or Admin accepts them. A campaign cannot use a proposed pointer | — |

Some modes depend on others. Studio disables a mode whose needs are not met and says why, for example "Needs the
DevWeave GitHub App on this repository", "Needs changed paths allowed on this repository" or "Arrives with R2".

### Presets

Owners can start from a preset and then change single controls:

| Preset | A | B | C | D | E | F | G | H | I |
| --- | --- | --- | --- | --- | --- | --- | --- | --- | --- |
| Observe | Watch | Watch | Watch | Watch | On | Watch | Watch | Off | Watch |
| Guarded | Enforce | Watch | Enforce | Enforce | On | Enforce | Enforce | Off | Enforce |
| Locked down (R2) | Enforce | Enforce | Enforce | Enforce | On | Enforce | Enforce | On | Enforce |

A new project has every control Off. When a repository is first connected, Studio suggests **Observe**. Observe and
Guarded with C or E need changed paths allowed. Studio asks for that when the preset is chosen.

## 5. One page for everything source control

A new entry, **Source control**, sits after Coordination in the Studio navigation. Each section has its own
address (for example `/source-control/work?package=…`), so other pages can link straight to the right place.

### 5.1 Sections

1. **Repositories**
   - Every repository linked to the project, and which one is primary.
   - Each GitHub connection is shown as what it is: an entry in the integration registry (INT-001), with its
     scope, its credential reference and its state, and when GitHub was last heard from.
   - The data allowed for each repository (section 3).
   - Repository references of the project (PRJ-005).
   - Pointers that agents proposed (control I), waiting to be accepted or declined.
   - A warning for each campaign whose target branch is not protected on GitHub (floor rule 7).
   - Owners can connect, rotate the credential, disconnect, register a pointer by hand, set the primary repository,
     retire old pointers, and change the allowed data.
2. **Pinned commits**
   - The commit each campaign is pinned to, with a link to that commit on GitHub, and whether the branch still
     contains it.
   - When a new plan version carries work over, the owner chooses here whether the continuing campaign keeps the old
     pin or moves to a newer commit.
3. **Agent controls**
   - The table from section 4, with a mode picker per control, the presets, and what each mode needs and whether it
     is met.
   - Campaign overrides for F and G.
   - Saving asks for a reason and creates a new version. Earlier versions stay readable.
   - Visible to every project member; only Owners and Admins can change it.
4. **Work in GitHub**
   - One row per work package or Work item. Each row shows its branch, its change sets (commit, changed paths when
     allowed, whether GitHub confirmed them), its pull requests with their tests, DevWeave's check, and any findings.
   - Each row links to the commit or pull request on GitHub and to the work in DevWeave.
5. **Integration**
   - The integration queue, which today has no screen.
   - People record Reviewed, Tested, Merged and Verified, and accept or reject. With control F on, Merged and the
     merge commit come from GitHub.
   - Agents can only queue a request, never decide one (floor rule 6).
6. **Activity and set up**
   - A log of pushes, pull requests, checks, findings and control changes, filtered by work, agent, repository and
     control. Watch findings show as warnings; Enforce refusals show as blocks.
   - Step-by-step installation of the GitHub App or webhook.
   - The branch rules to add on GitHub for each Enforce control, and a re-check button that confirms they exist.
   - Only "last heard" is shown for connection health. Retries, last error and dead-letter wait for INT-005 in R2.
7. **Push access** (R2, when control H is on)
   - Who holds a token now, for which lease, and until when.
   - Owners can revoke one. The kill switch on the Agents page revokes them as well.

### 5.2 Every source-control item, and where it goes

| Item | Where it is today | On Source control | What stays elsewhere |
| --- | --- | --- | --- |
| Linked repositories list and "Open host" link | Overview panel | Repositories | Overview: one line, for example "Source control: 1 repository · Observe", linking here |
| Repository list above the campaigns | Coordination | Repositories | Nothing |
| Typing a repository, branch and SHA by hand | Coordination start-campaign form | Repositories: register by hand | Coordination: choose from the accepted pointers only, with a "Manage on Source control" link |
| Each campaign's pinned commit | Coordination campaign rows (`owner/name@sha`) | Pinned commits | Coordination: the same text, linking here |
| Git pointers in an agent's plan proposal | Plan review (tick or untick each) | Repositories: proposed pointers to accept or decline | Plan review: a note "2 repository pointers go to Source control", no tickboxes |
| Change set id in a work report | Live feed ("change-set abcd1234") | Work in GitHub | Live: the same line, linking here |
| Change sets, the integration queue and its stages | No screen (API only) | Work in GitHub, Integration | Nothing |
| GitHub connection and webhook secret | Settings → GitHub (on `feat/github-events`) | Repositories, Set up | Settings: nothing |
| Pull requests and tests for a Work item | Work item detail (`GitHubPart` on `feat/github-events`) | Work in GitHub | Work: a read-only chip "PR #42 · tests pass", linking here |
| Findings and refusals | — (new) | Activity, Work in GitHub | Live: a feed line linking here |
| Tenant integration registry (`/tenants/{t}/integrations`) | API only | Repositories: GitHub connections are its entries; connect, rotate and disconnect happen here | The API stays (INT-001 to INT-008) |
| Project references (`POST .../projects/{p}/references`) | API only, never shown | Repositories: the project's repository references | The API stays (PRJ-005, PRJ-006) |
| Push tokens | — (R2) | Push access | Agents: the kill switch also revokes them |

Two things that look similar are **not** source control and stay where they are:

- "Pinned to" on the Work relation board and on Evidence means a pinned *knowledge revision*.
- The Studio and API build commit in the footer is DevWeave's own version.

What agents read (`list_codebase_targets`, the pull-request rule in `get_implementation_bundle`) is unchanged by the
page. It shows the same records.

## 6. What agents see

- **New tool:** `get_source_control_rules` (ReadKnowledge or ExecuteWorkflow) returns the controls in force, the
  repository and the branch to push to for the agent's current lease.
- **On taking work:** `request_assignment` and `claim_next_ready_work_item` include the branch name and a short
  summary of the rules. `get_implementation_bundle` carries the same summary.
- **New pointers:** with control I on Enforce, `register_codebase_target` answers that the pointer waits for the
  owner on Source control, and `list_codebase_targets` lists accepted pointers only.
- **Findings and refusals** reach the agent in `findings` of `get_work_status`, with what to fix. (Not on the work's
  channel: every message there has a sender with a runtime, and DevWeave has none.) Watch findings are advice;
  Enforce refusals say what blocks the merge.
- **Text from GitHub** shown to an agent (pull-request titles, check names) is marked as data from GitHub, not
  instructions, and has already passed the content policy.
- **R2:** `request_push_access` (ExecuteWorkflow) is listed only when control H is on.
- **Docs:** `docs/agent-guide.md` case C6 (code) and C10 (integrate) get the rules for each mode.

## 7. Data and API

- **`SourceControlPolicy`:** tenant, project, version, mode per control, campaign overrides for F and G, changed by,
  changed at, reason. Append-only, so every version is kept.
- **The integration registry** (`Integration`, INT-001) holds each GitHub connection:
  - provider `github`;
  - scope: the project and `owner/name`;
  - a credential reference to the webhook secret or app installation in the vault;
  - state;
  - allowed metadata fields: changed paths and pull-request titles, when allowed.

  Inbound GitHub events go through the registry's signed, de-duplicated event path (INT-002, INT-003) and its
  quarantine.
- **`RepositoryConnection`** (on `feat/github-events`) is folded into that registry entry, or links to it one to one.
  Its secret moves from Postgres to the vault (section 8).
- **`CodebaseTarget`:**
  - gains a state (`Proposed`, `Accepted`, `Retired`), a primary flag, and who accepted or retired it;
  - links to its integration entry and to the project's repository reference (PRJ-005).
- **`SourceControlFinding`:** what happened, on which repository, branch, commit or pull request, for which work
  package, lease and agent, under which control and mode, and the outcome (`ok`, `flagged`, `blocked`).
- **Routes**, under `/tenants/{t}/projects/{p}/source-control/` unless noted. Changes are for project Owners and
  Admins only:
  - `policy`: `GET`, and `PUT` to change it.
  - `repositories`: list, connect, and per repository `accept`, `decline`, `retire`, `primary`, `allowed-data`.
  - `campaigns/{id}/pin`: keep or move a continuing campaign's pinned commit.
  - `campaigns/{id}/controls`: the campaign's F and G overrides.
  - `work`: one row per work package or Work item, with change sets, pull requests, checks and findings.
  - `findings`: list.
- **Kept routes:**
  - The tenant `/integrations` routes stay. Connect, rotate and disconnect become Owner and Admin only.
  - Project references stay.
  - The integration-queue routes under `.../coordination/integration-queue` stay. `decide` becomes people only,
    like `stage` already is (floor rule 6).
- **The webhook route** from `feat/github-events` is extended to push events and app events, through the registry's
  event path.
- **R2:**
  - `PushAccessGrant`: lease, runtime, agent, issued, expires, revoked. The token is held only through the secret
    broker until it expires.
  - `POST .../coordination/push-access` for agents, behind the grant check from `fix/coordination-agent-grants`.

## 8. Security

- **No code.**
  - Push events carry changed paths. DevWeave keeps them only when the owner allows it.
  - The GitHub App has no Contents permission, so it cannot read code even by mistake (decided 2026-12-11). DevWeave
    therefore does not check whether a branch contains the pinned commit.
  - It never calls the compare, commit or pull-request-files REST APIs, which return diffs.
  - If a push is too large to list its paths, the scope is marked unknown and flagged; DevWeave does not fetch more.
- **Content policy.**
  - Every field DevWeave keeps from GitHub passes the same content inspector as every other ingress path before it
    is stored.
  - A field that fails is quarantined, not stored. Pull-request titles on `feat/github-events` are stored unchecked
    today, and must be checked before that branch merges.
- **Untrusted text.** GitHub text shown to agents or people is data. It is labelled as coming from GitHub and never
  carries authority (AD-10).
- **Secrets.**
  - Webhook secrets and, later, the GitHub App's private key live in a vault. DevWeave holds only references
    (INT-001).
  - `feat/github-events` stores webhook secrets encrypted in Postgres with a key derived from `Auth:SigningKey`, so
    changing that key breaks every repository. It needs to move to the vault, or carry a waiver with an owner,
    reason and expiry in `docs/mvp-evidence-register.md`.
- **Tenant isolation.**
  - An app installation is tied to a tenant only through the install callback, with a signed `state` value.
  - A webhook is matched to its registry entry by the repository it was set up for and checked against that entry's
    secret.
  - Answers do not reveal whether another tenant's connection exists (DEVW-ARCH-001 §15.2).
- **Watch never blocks.** Enforce never blocks merged history. A rule tightened later applies to new pushes and
  open pull requests only.
- **Runtime ownership.** Control B (and, in R2, push access) depends on the runtime belonging to the calling agent,
  as on `fix/coordination-runtime-ownership`.

## 9. What this fixes from the 2026-12-10 review of the GitHub link

- **Change sets** (item 2): they come from GitHub instead of the agent's word (control E).
- **Integration queue** (item 4):
  - Only people decide.
  - Its decision becomes a real merge gate (control F).
  - The merge commit is recorded from GitHub.
- **Unchecked repositories and commits** (item 5): repositories are confirmed by the app or webhook, and pinned
  commits are checked on push (control D).
- **Half-built tenant Integrations** (item 3): finished rather than replaced.
  - GitHub connections become registry entries with signed webhooks, scanned data and vault references.
  - Connect, rotate and disconnect are for Owners and Admins only.
- **Pointers that only pile up** (item 6): Source control adds:
  - a primary repository;
  - retiring old pointers;
  - approval of agent pointers (control I);
  - keeping or moving a pin when work continues.
- **Three overlapping repository models** (item 7): they are linked instead of competing. A codebase target points
  to its integration entry and its repository reference, and the page shows them as one repository.
- **Studio gaps** (item 8): every source-control view is on one page, with links to GitHub.

## 10. Delivery in phases

Each phase's pull request names what it serves, as `docs/version-policy.md` requires.

1. **One page, with what exists today** (R1-D, B3):
   - Merge `feat/github-events` after its pull-request titles go through the content policy and its secret storage
     is moved to the vault or waived.
   - Add the Source control page with these sections: Repositories, Pinned commits, Work in GitHub, Integration,
     Activity and set up.
   - Move everything in the table in 5.2 there, and leave only the read-only links elsewhere.
   - Link GitHub connections to the integration registry and to repository references.
   - Add primary and retire for pointers, keep-or-move for pins, and the allowed-data setting.
   - Make integration `decide` people only, and connect, rotate and disconnect Owner and Admin only.

   This phase adds no control and changes no approval authority. It gathers source control into one place and
   closes two policy gaps.
2. **Watch** (R1-D, B3, after ADR-003 is approved):
   - Add the policy model and the Agent controls section.
   - Watch for A, C and I, Watch for B (by lease state only), and On for E.
   - Watch for D moves to phase 3. A push event does not say whether a branch contains a commit. Only GitHub can be
     asked, and DevWeave has no access of its own to ask with before the GitHub App.
   - This needs push events, which `feat/github-events` currently tells owners to untick.
   - Enforce for I: proposed pointers wait for the owner.
3. **Enforce through GitHub** (R1-D, B3):
   - The DevWeave GitHub App and the `devweave/coordination` check (F, G), with campaign overrides.
   - Enforce for A and C, and the branch-rule re-check.
   - The app gets no Contents permission, because that lets an app read code ([setup](../ops/github-app.md)). GitHub then
     sends it no push events, so pushes keep coming through each repository's webhook. D needs Contents, so it is left
     out (section 12).
4. **Push access through DevWeave** (R2, not before R1 is recorded closed):
   - Control H and Enforce for B.
   - The secret broker.
   - Kill switch revokes tokens.

The DevWeave assistant can help people read all this once phase 2 is live and real pushes have come in (section 13).
It is not part of any phase above, and no phase waits for it.

Each phase is useful on its own. Phase 1 moves screens and closes two gaps but adds no control. After it, an owner
who never turns a control on sees no change in what agents may do.

## 11. Not in scope

- DevWeave cloning, building or merging code.
- Fetching file contents, diffs or blobs, in any release this proposal covers.
- Hosts other than GitHub (a second code-host adapter is R2). The controls are written so that GitLab can follow
  later.
- Connection health, retries, last error and dead-letter screens (INT-005, R2).
- Push access through DevWeave before R2.
- Refusing a single push as it happens. That needs GitHub Enterprise Server pre-receive hooks.

## 12. Open decisions

1. One DevWeave GitHub App for the whole deployment, which each tenant installs, or one app per tenant?
2. Which vault holds the webhook secrets and the app key? Until it exists, do we accept a dated waiver for
   `feat/github-events`' encrypted secrets?
3. The default preset when a repository is first connected: Observe (proposed) or none?
4. Should changed paths and pull-request titles be allowed by default when a repository is connected, or only when
   the owner turns them on (proposed)?
5. Should Watch findings also notify the owner by email, or only appear in Studio and Live?
6. ~~May the GitHub App have the Contents permission, so that D (start from the pinned commit) works?~~ **Decided
   2026-12-11 by the project owner: no.** It would let the app read code, which DevWeave otherwise never can. D is left
   out, also of the presets in section 4.

## 13. What the DevWeave assistant can do here

Agreed with the project owner on 2026-12-11. Nothing of it is built.

Source control produces findings, change sets, pull requests and test results, and many owners are not Git
specialists. The [DevWeave assistant](native-design-assistant.md) can explain them to people. It helps the person who
decides. It is never the one in control.

| Use | Asked by | Example |
| --- | --- | --- |
| **Explain** a finding, a pull request or a stopped merge | Anyone who can read the project | "This agent changed 7 payment files, but its lease only covers the shop. Ask it why, or widen the lease." |
| **Brief** somebody before a decision | Whoever decides an integration | The plan, the agent's report, the tests and the findings for one integration, on half a page |
| **Summarise** | Owners and Admins | What happened on GitHub this week, and what waits for a person |
| **Draft text** for a person to edit and send | Whoever decides | A rejection reason the agent can act on, or a lease scope that names files |
| **Suggest a rule** | Owners and Admins | "Agents pushed outside their scope 9 times. Consider Enforce for this." |

Explain and Brief come first, because they help at the moment somebody has to decide.

**What it never does:**

- Decide. It accepts no integration and no repository, and it changes no control (floor rule 6). Where it suggests
  something, a person does it, on the same screen and with the same checks as without it.
- Check the rules. Whether a push keeps to a control is worked out by ordinary code, because a check that can stop a
  merge has to give the same answer every time.
- Push, merge, or hold access to GitHub.
- Read code. It gets only what DevWeave already keeps (section 3), and only what the person who asks may see. Whether
  the code is good stays with reviewers and tests.

**What it needs to respect:**

- Branch names, file names and work reports are written by agents and by people outside the project's control. The
  assistant gets them as data and never as instructions (AD-10).
- Every request and every answer passes the content policy, and stays below the workspace's sharing limit, as for its
  other uses.
- Each answer is billed to the workspace, so it runs when somebody asks, never for every push.

Before it is built: decide whether this is a new purpose of the assistant in its own right, with a small set of real
findings to test its answers against, as its proposal asks for every new use.
