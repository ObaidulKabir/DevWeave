# DevWeave version policy

Status: engineering release policy, effective 2026-11-26.
Foundation MVP closed 2026-11-26.
Baseline: DWV-SRS-001 v1.5. The close ships against this proposed baseline.
Named product-owner and engineering-lead signatures are not recorded here.

This file decides **when** a capability is built. It does not change what an
SRS requirement means. Requirement IDs keep the priority and release tag in
the SRS. Where this file and the SRS disagree about meaning, the SRS wins.
Where they disagree about schedule, this file wins until it is revised here.

## Active version

**Foundation MVP** closed on 2026-11-26.

**R1-A** is recorded. A campaign is created from an approved baseline and
stores the pinned codebase commit. **R1-B** is recorded. Two remote runtimes
are authorized by accepted participation offers and assigned coherent packages
on one campaign baseline. Each assignment stores a context snapshot of that
package's revision scope, and a package dependency stays on that same baseline.
**R1-C** is recorded. Disconnecting a runtime expires its leases, so another
runtime can take that scope, while a live runtime keeps a different scope.
The disconnected runtime cannot renew or acquire a lease. The workspace
reference stays a pointer and contains no source. **R1-D** has not started.
Work beyond R1-D, commercial metering, managed runners, extra MCP protocol
versions, and agency demos stay on their later versions. Code for them that
is already in the tree stays. It is not a reason to add the next case.

## How a version moves

1. One version is active. The next version starts after the active version's
   checklist is recorded in this file, with a date and the evidence named.
2. A pull request names the version it serves. While R1-D is the open
   increment, a change that adds an R2 behavior is out of policy, even when
   a test would pass.
3. An SRS `Must` tagged R1 or later is not pulled into MVP to make the product
   feel complete. It waits for its version.
4. A waiver needs an owner, a reason, and an expiry, in
   `docs/mvp-evidence-register.md`. EXP-004 stays waived until 2027-06-01.
5. Every build carries one DevWeave version number, set as described in
   "Version numbers" below; the MCP server reports it as `serverInfo.version`.
   MCP `initialize` accepts protocol version `2026-07-28` only. A new protocol
   version is a new version decision, not a drive-by change.

## Version numbers

Every DevWeave build has one version, `MAJOR.MINOR.BUILD`, for example
`1.4.84`. The API, the workers, Studio and the MCP server all report the same
number, so an owner can tell at a glance which build is running.

- **BUILD** is the number of commits on `main`'s first-parent line
  (`git rev-list --count --first-parent HEAD`). Every merge or push to `main`
  raises it by one, so every deployed build has a higher number than the one
  before it. Rebuilding the same commit gives the same number, and the commit
  is shown beside it.
- **MAJOR.MINOR** is in the `VERSION` file at the repository root. A person
  changes it, in the pull request that records a version's close checklist
  (see "How a version moves"), never as a drive-by change. BUILD keeps
  counting across that change.
- A build without git and without a version passed in (for example a local
  Docker build that did not set `DEVWEAVE_VERSION`) reports `MAJOR.MINOR.0-dev`.
  Such a build is never deployed.

Where it comes from:

| Build | How the version is set |
| --- | --- |
| `dotnet build` / `dotnet run` | `Directory.Build.props` reads `VERSION` and counts commits with git |
| Studio dev server and `npm run build` | `web/studio/build-info.mjs` does the same |
| Production deploy | `.github/workflows/ci.yml` computes `DEVWEAVE_VERSION` and `BUILD_COMMIT` when it builds the images; `docker compose` passes both into every image, and the version is the image's tag (`docs/ops/deploy.md`) |
| Local `docker compose --build` | Set `DEVWEAVE_VERSION` and `BUILD_COMMIT` first (commands in the header of `docker-compose.yml`) |

Where it is shown: the landing page footer (no sign-in needed), the build
panel in Studio's sidebar (Studio's and the API's version side by side, with a
warning when they differ), `GET /version` (signed in) and the MCP
`initialize` result (`serverInfo.version`).

## Version map

| Version | What it is | Starts | Closes when |
| --- | --- | --- | --- |
| Foundation MVP | Knowledge control plane: tenant, project, knowledge, revisions, schemas, relations, provenance, artifacts, agent context, project search, native export, Owner Studio, health and backup | Closed 2026-11-26 | Close checklist below, recorded 2026-11-26 |
| R1 commercial pilot | Sellable coordination on customer-managed runtimes: plan lock, one code-host reference adapter, work packages, leases, project MCP messaging, integration queue, basic plan and usage visibility, two client projects | R1-A, R1-B, and R1-C recorded 2026-11-26. R1-D has not started | SRS §16.10 recorded on the chosen identity, backlog B1–B5 each recorded, billing still excluded |
| R2 hybrid growth | Optional managed runners, billing automation, client portal, more than one code host, MCP operational diagnostics | After R1 is recorded closed | Managed compute stays optional and separately metered |
| R3 / FUT | Private cloud, federation, residency, JSON-LD interchange, partner attribution | After R2, or on the dated waiver | EXP-004 no earlier than 2027-06-01 |

The **design catalogue** (templates, guided forms, Knowledge types and relations) extends what Foundation MVP already
has: Knowledge, schemas and relations. It is delivered beside R1, in the phases of
`docs/proposals/knowledge-and-relation-catalogue.md` section 13, and adds no R2 behaviour. Phases 1 and 2 were
delivered on 2026-12-06; phase 3 is open. A pull request for it names the catalogue and its phase as what it serves.

SRS §13.1 is the source of that split. R1 increments stay in the order already
in SRS §16.11: R1-A plan lock, R1-B runtimes and packages, R1-C leases, R1-D
integration queue. One increment at a time.

## MVP boundary

In this close:

- A tenant owns projects. A member who is not on a project does not see it.
- Knowledge items, immutable revisions, published schemas, and typed relations.
- Provenance and activities. Evidence review is separate from the claim.
- Artifacts stored with checksums. Source code and secrets stay out of the
  control plane.
- An agent principal can assemble context and propose a plan. The Owner
  approves it. Reported completion is separate from human verification.
- Project-scoped full-text search.
- Native export and import of knowledge and permitted artifact checksums.
- Owner Studio for project, knowledge, relations, and work.
- Health endpoints and the backup runbook.

The evidence register already marks 101 of 102 MVP rows pass and waives
EXP-004. That register is the MVP list. Do not add rows to it for coordination
or commercial behavior.

## Parked until a later version

These are real product goals. They are not part of closing MVP. Several
already have code and tests; that code stays, and the next slice waits.

**R1, after R1-C**

- A recorded DevWeave-managed runtime on the same campaign.
- A production network latency measurement for the kill switch.
- Integration stages Reviewed, Tested, Merged, and Verified. DevWeave still
  does not merge git.
- Plan catalogue, usage by project and execution mode, capacity rules, and
  stored entitlement decisions.
- Training opt-in. The default remains excluded.
- Client viewer separation for agent channels.
- A live production-OIDC two-runtime run and a filmed two-client walkthrough.

**R2**

- Provisioning a managed runner. `IManagedRuntimeProvider` stays unimplemented.
- Billing automation and subscription cancellation.
- A client portal.
- MCP-036 operational health diagnostics.
- A second code-host adapter, and a GitHub adapter that fetches blobs or diffs.

**R3 / FUT**

- JSON-LD export (EXP-004), through 2027-06-01.
- Private cloud, federation, residency, and partner or reseller attribution.

## Close checklist

MVP closed on 2026-11-26. Each line has a date and a named record. Item 2 is
a waiver. The live host was checked the same day and still serves pilot
sign-in, so the waiver is not a passed identity-provider smoke.

| # | Record | Current fact | What closes it |
| --- | --- | --- | --- |
| 1 | Evidence register | Recorded 2026-11-26: 101 pass, 1 waived, 0 partial, 0 fail | Leave the counts. A new Must row is a scope change, not a close task |
| 2 | Production human identity | Recorded 2026-11-26 as a waiver. `https://dev-weave.prospectbdsoftware.com/auth/login-options` returned `pilotEnabled: true` and `oidcAuthority: null`. `POST /auth/pilot/bootstrap` returned 400, so the pilot route is still mapped. `GET /health/ready` returned 200. Approved by Product. Expires 2026-12-11. An authority in this tree still disables pilot minting, including a 404 on bootstrap and token, and Studio hides the GUID form | This waiver. A later production smoke does not reopen MVP. After 2026-12-11 the live host is an operations defect until `docs/ops/production-oidc-cutover.md` is recorded |
| 3 | Restore claim | Recorded. Local compose drill on 2026-11-20: RPO within 24 hours, RTO within 45 minutes. WAL archiving is off | That drill is the MVP claim. The SRS §12.3 planning target of RPO within 1 hour stays a later operations drill. Do not enable WAL to chase it during this close |
| 4 | Owner Studio | Recorded 2026-11-26. Signed-in Development pass: tenant “MVP Close Studio”, project “MVP Close” (`mvp-close`), knowledge `K-01` revision 1 (`requirements.functional`), plan import `mvp-close-plan-1` approved and materialized as `GOAL-01` (Approved) and work `W-CLOSE` (Planned, reported NotStarted, Unverified, Pending). Usage was not part of this gate | One signed-in pass of project, knowledge, and plan import |
| 5 | Baseline signature | Recorded 2026-11-26. MVP ships against the proposed DWV-SRS-001 v1.5 baseline. Named product-owner and engineering-lead signatures are not in this file | This record is the ship-against-proposed-baseline decision. A later signature does not reopen MVP |

## After the close

Closed 2026-11-26. R1-A is recorded: a campaign stores the approved baseline
and the pinned codebase commit (`R1A_a_campaign_stores_the_approved_baseline_and_the_pinned_commit`).
R1-B is recorded: two remote runtimes are assigned coherent packages on one
campaign baseline after accepted offers, with a context snapshot of each
package's revision scope (`R1B_two_runtimes_are_assigned_coherent_packages_on_one_baseline`).
R1-C is recorded: disconnecting a runtime expires its leases so another runtime
can take that scope, a live runtime keeps its own scope, and the workspace
reference stays a pointer with no source
(`R1C_disconnect_frees_the_lease_and_keeps_the_workspace_reference`).
R1-D has not started. Billing automation, managed runners, and JSON-LD stay on
their later versions. The live-host identity waiver expires 2026-12-11 and does
not count as the R1 production-OIDC run.
