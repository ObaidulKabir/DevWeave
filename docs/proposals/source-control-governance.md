# Proposal: owner-chosen control over how agents use GitHub

Status: proposal, decisions open · Date: 2026-12-10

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
All of it lives on a new Studio page, **Source control**.

Proposed decisions (section 11 lists what is still open):

- Controls are set per project by a project Owner or Admin. Every change is versioned and audited with a reason.
- Watch never blocks anything. Enforce works only through GitHub's own branch rules, DevWeave's required check, or
  push access that DevWeave hands out.
- Code never enters DevWeave. It reads names, numbers, states and file paths, never file contents or diffs.
- Agents always know the rules in force. They are told when they take work, and they can ask at any time.

## 2. What GitHub lets a control plane do

github.com has no server-side hook that can refuse one push as it happens (that exists only on GitHub Enterprise
Server). So DevWeave has four ways to govern, and each control below uses one or more of them:

| Lever | What it does | Needs |
| --- | --- | --- |
| Watching | Push, pull request and check events tell DevWeave what happened | A webhook (as on `feat/github-events`) or the DevWeave GitHub App |
| Branch rules | GitHub refuses pushes to branches an agent may not touch, and refuses merges without a pull request, a review or a passing check | GitHub rulesets. Private repositories need GitHub Pro, Team or Enterprise |
| Required check | DevWeave posts a `devweave/coordination` check, and the branch rules require it to pass before a merge | The DevWeave GitHub App (it posts check runs) |
| Push access | Agents have no GitHub write access of their own. DevWeave gives a one-hour token for one repository, and only while the agent holds a live lease | The DevWeave GitHub App, and its private key kept by DevWeave |

## 3. The controls

| # | Control | Watch | Enforce | Enforce needs |
| --- | --- | --- | --- | --- |
| A | **Push to the lease's branch.** Each lease works on its own branch, `devweave/<work key>-<fence>`, for example `devweave/W-12-f3` | Flags agent pushes and pull requests from any other branch | GitHub branch rules let agents create and update only `devweave/**`. People keep full access | Rulesets. Agents' GitHub accounts, or the app, must not be repository admins |
| B | **Push only while holding a live lease** | Flags a push to a lease branch after its lease expired, was released or was stopped | Agents get push access only through DevWeave (control H), so no live lease means no token | Control H |
| C | **Stay inside the lease's scope.** Changed paths must sit inside the lease's `resourceScope` | Flags each push that changes paths outside it | The merge check fails until the out-of-scope changes are gone | Control F |
| D | **Start from the pinned commit.** The branch must contain the campaign's pinned commit | Flags a branch that does not | The merge check fails | Control F |
| E | **Take change sets from GitHub** | DevWeave records a change set from every push and marks any agent-reported one that does not match. "Enforce" does not apply | — | Watching |
| F | **Merge only with DevWeave's check** | DevWeave posts the check as *neutral*, with its findings, so it never blocks | DevWeave posts pass or fail, and the owner makes the check required on the target branch. It passes only when the work is still on the current plan, its work report says Succeeded, its integration request was accepted, and every Enforce control above holds | The DevWeave GitHub App, plus a ruleset requiring the check |
| G | **A person reviews before merge** | Shows whether the target branch requires an approving review | DevWeave's check also waits for an approving review by a person, not an agent | Control F |
| H | **Push access through DevWeave** | — (On or Off) | Agents ask for access with `request_push_access`. DevWeave checks the lease, its fence, the runtime's owner, the grant, the plan and the kill switch, then gives a token for that one repository. It renews only while the lease is kept alive. A kill switch or a lost lease revokes it | The DevWeave GitHub App and its key. Agents' own GitHub write access removed |

Some modes depend on others; Studio disables a mode whose needs are not met and says why, for example "Needs the
DevWeave GitHub App on this repository" or "Needs control F on Enforce".

### Presets

Owners can start from a preset and then change single controls:

| Preset | A | B | C | D | E | F | G | H |
| --- | --- | --- | --- | --- | --- | --- | --- | --- |
| Observe | Watch | Watch | Watch | Watch | On | Watch | Watch | Off |
| Guarded | Enforce | Watch | Enforce | Enforce | On | Enforce | Enforce | Off |
| Locked down | Enforce | Enforce | Enforce | Enforce | On | Enforce | Enforce | On |

A new project has every control Off. When a repository is first connected, Studio suggests **Observe**.

## 4. The Source control page

A new entry, **Source control**, sits after Coordination in the Studio navigation. It has four sections:

1. **Repositories**
   - Every repository linked to the project, and which one is primary.
   - How each is connected: webhook heard, app installed and its permissions, branch rules found on GitHub.
   - The commit each campaign is pinned to, with links to that commit on GitHub.
   - Owners can connect, set up again, disconnect, set the primary repository and retire old pointers.
2. **Agent controls**
   - The table from section 3, with a mode picker per control, the presets, and what each mode needs and whether it
     is met.
   - Saving asks for a reason and creates a new version. Earlier versions stay readable.
   - Visible to every project member; only Owners and Admins can change it.
3. **Activity**
   - Pushes, pull requests, checks and findings, newest first.
   - Filters by work package, agent, repository and control.
   - Each row links to the commit or pull request on GitHub and to the work in DevWeave.
   - Findings from Watch are shown as warnings, refusals from Enforce as blocks.
4. **Set up**
   - Step-by-step installation of the GitHub App or webhook.
   - The branch rules to add on GitHub for each Enforce control, and a re-check button that confirms they exist.

What moves here:

- **Overview → Linked repositories** becomes a short summary card that links to this page.
- **Settings → GitHub** from `feat/github-events` moves here.
- **Coordination** keeps its repository picker when a campaign starts, and links here.
- **Work** keeps the pull-request status on each item (`GitHubPart` on `feat/github-events`).
- **Live** shows findings from Watch and refusals from Enforce in its feed.

## 5. What agents see

- **New tool:** `get_source_control_rules` (ReadKnowledge or ExecuteWorkflow) returns the controls in force, the
  repository and the branch to push to for the agent's current lease.
- **On taking work:** `request_assignment` and `claim_next_ready_work_item` include the branch name and a short
  summary of the rules. `get_implementation_bundle` carries the same summary.
- **Push access:** `request_push_access` (ExecuteWorkflow) is listed only when control H is on.
- **Findings and refusals** reach the agent on its work's channel, with what to fix. Watch findings are advice;
  Enforce refusals say what blocks the merge.
- **Docs:** `docs/agent-guide.md` case C6 (code) and C10 (integrate) get the rules for each mode.

## 6. Data and API

- **`SourceControlPolicy`:** tenant, project, version, mode per control, changed by, changed at, reason.
  Append-only, so every version is kept.
- **`RepositoryConnection`** (from `feat/github-events`): gains the app installation id and a link to the project's
  codebase target.
- **`SourceControlFinding`:** what happened, on which repository, branch, commit or pull request, for which work
  package, lease and agent, under which control and mode, and the outcome (`ok`, `flagged`, `blocked`).
- **`PushAccessGrant`:** lease, runtime, agent, issued, expires, revoked. The token is kept only encrypted and only
  until it expires, so a kill switch can revoke it.
- **Routes:**
  - `GET` and `PUT /tenants/{t}/projects/{p}/source-control/policy` (`PUT` for project Owners and Admins only)
  - `GET .../source-control/findings`
  - `POST .../coordination/push-access` (agents, behind the grant check from `fix/coordination-agent-grants`)
  - the signed GitHub webhook route from `feat/github-events`, extended to push events and app events

## 7. Security and principles

- **No code in DevWeave.** Push events carry file paths. GitHub's compare API also returns diffs; DevWeave reads only
  `status` and `files[].filename` and throws the rest away without storing it.
- **Secrets.** Watching needs the webhook secret (already on `feat/github-events`). F and H need the GitHub App's
  private key. That changes the rule "no secrets in DevWeave" to "no customer code and no customer credentials; only
  DevWeave's own app key". The key belongs in a key vault, not in Postgres.
- **Tenant isolation.**
  - An app installation is tied to a tenant only through the install callback, with a signed `state` value.
  - Every webhook is checked against its own secret, and against the repository it was set up for.
  - Push tokens are scoped to one repository.
- **Watch never blocks.** Enforce never blocks merged history. A rule tightened later applies to new pushes and
  open pull requests only.
- **Runtime ownership.** Push access depends on the runtime belonging to the calling agent, as on
  `fix/coordination-runtime-ownership`.

## 8. What this fixes from the 2026-12-10 review of the GitHub link

- **Change sets** (item 2): they come from GitHub instead of the agent's word (control E).
- **Integration queue** (item 4): its decision becomes a real merge gate (control F), and the merge commit is
  recorded from GitHub.
- **Unchecked repositories and commits** (item 5): repositories are confirmed by the app or webhook, and pinned
  commits are checked on push (control D).
- **Studio gaps** (item 8): the Source control page covers them.

## 9. Delivery in phases

1. **Page and repositories:**
   - Merge `feat/github-events`.
   - Add the Source control page with the Repositories and Set up sections.
   - Move Settings → GitHub there.
2. **Watch:**
   - Add the policy model and the Agent controls section.
   - Watch for A–D, and On for E. This needs push events, which `feat/github-events` currently tells owners to untick.
   - Activity section and Live feed.
3. **Enforce through GitHub:**
   - The DevWeave GitHub App and the `devweave/coordination` check (F, G).
   - Enforce for A, C and D, and the branch-rule re-check.
4. **Push access through DevWeave:**
   - Control H and Enforce for B.
   - Kill switch revokes tokens.

Each phase is useful on its own, and an owner who never turns a control on sees no change.

## 10. Not in scope

- DevWeave cloning, building or merging code.
- Hosts other than GitHub. The controls are written so that GitLab can follow later.
- Refusing a single push as it happens. That needs GitHub Enterprise Server pre-receive hooks.

## 11. Open decisions

1. One DevWeave GitHub App for the whole deployment, which each tenant installs, or one app per tenant?
2. Where the app's private key is kept: a key vault (recommended) or encrypted in Postgres like the webhook secrets?
3. Are controls set per project (proposed) or per repository within a project?
4. The default preset when a repository is first connected: Observe (proposed) or none?
5. Should Watch findings also notify the owner by email, or only appear in Studio and Live?
