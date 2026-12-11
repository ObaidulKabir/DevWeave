# The DevWeave GitHub App

Status: preparation for source-control phase 3 (ADR-003). DevWeave cannot use an app yet. This page says what to register, so
that it is there when phase 3 is built.

Until now GitHub writes to DevWeave, and DevWeave never writes to GitHub. To let a merge wait for DevWeave, DevWeave has to post a
check on the pull request, and GitHub takes checks only from a GitHub App.

## What it may do

| Repository permission | Level | Why |
| --- | --- | --- |
| Checks | Read and write | Post the `devweave/coordination` check |
| Pull requests | Read-only | See which commit a pull request is at, and whether a person approved it |
| Metadata | Read-only | GitHub always adds it. DevWeave reads with it which rules protect a branch |

Everything else stays on **No access**, above all **Contents**. That permission lets an app read the code.

Two things follow from leaving it out:

- **Pushes keep coming through the webhook of each repository.** GitHub sends push events to an app only when the app may read
  Contents. The webhook that exists today needs no such permission, so it stays.
- **"Start from the pinned commit" is not possible this way.** GitHub answers whether a branch contains a commit only to somebody who
  may read Contents, and its answer contains the changes themselves. DevWeave does not offer this control.

This is a decision (ADR-003, 2026-12-11), not only a setting: do not add Contents to the app later to make something work.

## Register it

Do this once for a DevWeave server, with the GitHub account or organization that will own the app. Each workspace then installs the
same app on the repositories it chooses.

1. At GitHub, open **Settings > Developer settings > GitHub Apps > New GitHub App**.
2. **GitHub App name:** at most 34 characters, and not used by anybody else. It is shown beside the check, so a name people recognise
   is best.
3. **Homepage URL:** the address of your DevWeave.
4. **Callback URL**, **Request user authorization** and **Device Flow:** leave them empty or off. The app never acts for a person.
5. **Webhook:** untick **Active** for now. Phase 3 says which address and secret to enter.
6. **Permissions:** the three above.
7. **Where can this GitHub App be installed?** **Only on this account** while you try it. Change it to **Any account** before other
   workspaces install it.
8. Press **Create GitHub App** and write down the **App ID**. It is not a secret.

Do not create a private key yet. Whoever has it can act as the app in every repository it is installed on. When it is created, put it
into its file directly: never in this repository, in a chat or in a ticket.

## Where the private key is kept

In a file on the server that only the API can read. The project owner decided that on 2026-12-11. ADR-003 asks for a vault, so this is
an exception with an end date, 2027-03-10, in the waiver log of `docs/mvp-evidence-register.md`.

| Place | For | Against |
| --- | --- | --- |
| **A file on the server (chosen)** | Nothing new to run | Whoever controls the server has the key |
| A secret manager, hosted or your own | Access is recorded, the key can be changed without touching the server | One more service to run or pay for |

DevWeave is told only where the file is. A secret manager that puts its secrets into files can take over later without a change in
DevWeave.

Create the key when phase 3 is ready to go live, not before. This page then says which setting names the file.

## Rules on GitHub

DevWeave's check only stops a merge when the branch requires it: **Settings > Rules > Rulesets** in the repository, with **Require
status checks to pass** and `devweave/coordination`. Private repositories need GitHub Pro, Team or Enterprise for that.
