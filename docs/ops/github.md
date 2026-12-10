# Connect a project to GitHub

GitHub can tell DevWeave what happens to a project's pull requests. People then see, next to each piece of work, whether its tests pass and whether it is merged, and agents are told the same. DevWeave receives names, numbers, states and links. It never reads code, and it needs no access to your GitHub account.

## Set it up

You need to be an Owner or Admin of the project in DevWeave, and an admin of the repository on GitHub.

1. In Studio, open **Source control**, write the repository as `owner/name` and press **Connect**.
2. Studio shows an address and a secret. Open the link it gives you, and paste both into the new webhook.
3. Choose content type `application/json`, then **Let me select individual events**: *Pull requests*, *Check runs* and *Statuses*. Untick *Pushes*.
4. Press **Add webhook**. GitHub writes at once, and Studio says **It works**.

The secret is shown once. If you lose it, or somebody saw it, press **Set it up again**: the address stays the same, the old secret stops working, and you paste the new one into the webhook.

A project can have up to 20 repositories. If two projects share one, connect it in both and add two webhooks.

Each connected repository is also an entry in the workspace's integration registry, with provider `github`, scope `project:{projectId}/repo:{owner/name}` and credential reference `repository-connection:{connectionId}`. Its allowed metadata fields list what DevWeave may take from GitHub's messages. **Disconnect** disconnects the entry too, and **Set it up again** connects it again and rotates its credential reference. The reference stays the same text, because the secret still lives on the same connection; the entry's update time and the audit log show the rotation.

## What DevWeave may read

Under each repository, **Read pull request titles** decides whether DevWeave keeps pull request titles and finds work by them. It is off for every new connection, because people write anything in a title. Only a project Owner or Admin can change it, and each change is in the audit log (`project.repository.allowed_data_changed`). When you turn it off, the titles DevWeave kept are emptied at once.

| Always taken from GitHub | Only with **Read pull request titles** |
| --- | --- |
| `pull_request.number`, `pull_request.state`, `pull_request.head.ref` (the branch name), `pull_request.head.sha`, `pull_request.updated_at`, `check_run.name`, `check_run.status`, `check_run.conclusion`, `check_run.html_url`, `status.context`, `status.state`, `status.target_url` | `pull_request.title` |

The same list is in the repository's integration registry entry. The API is `PUT /tenants/{tenantId}/projects/{projectId}/repositories/{id}/allowed-data` with `{ "pullRequestTitles": true }` or `false`.

## Content policy

A branch name and a title are written by people, so they pass the same content policy as everything else DevWeave takes in, before anything is kept or work is looked for in them. Text with a secret in it (a key, a token, a password assignment, a database address) or with code in it (a diff, for example) does not pass.

- If the title does not pass, it is not kept, and work is found by the branch name only.
- If the branch name does not pass, neither the branch name nor the title is kept, and no work is found. Only the number and the state are kept.

Either way GitHub gets 200, and DevWeave's answer says what did not pass and why.

## Rules for agents

Under **Source control > Agent controls** an Owner or Admin says how far each control goes: **Off**, **Watch** (DevWeave shows it and never blocks) or **Enforce**. Every project starts with everything off. A change needs a reason, makes a new version and is in the audit log; earlier versions stay readable. Agents read the rules with the tool `get_source_control_rules`.

| Control | Today |
| --- | --- |
| Agents add repositories | Off, Watch or Enforce. Watch marks what an agent adds until somebody says it is right. With Enforce it waits until an Owner or Admin accepts it: no campaign starts from it and agents are not shown it. That also holds for repositories in a plan an agent proposed, after the plan is approved. What people add is never held back |
| The others | Not built yet. Studio says what each one needs |

The API is `GET` and `PUT /tenants/{tenantId}/projects/{projectId}/source-control/policy`.

## How a pull request finds its work

Its branch name has to contain the key of the work, in capitals or not: `feature/w-12-checkout` names `W-12`. Where the repository lets DevWeave read titles, the title counts too: `W-12: check out` also names `W-12`. One pull request can name several pieces of work. The description does not count, because people mention other work there. A key that is only letters, such as `login`, goes in brackets: `[login] Remember me`. Git allows no brackets in a branch name, so such a key can only be named in a title, and only where titles are read.

Agents are told what to write when they take work, according to that setting.

Pull requests from forks are not shown. On a public repository anybody can open one and name any work in it.

## What DevWeave does with it

- A message never changes the work. A merged pull request is not checked or approved work; a person still decides.
- The tests shown are those of the newest commit. When a test runs again, the newest run counts.
- Messages may arrive late or twice. One that describes an earlier moment changes nothing.
- Pull requests from before you connected show up the next time something happens to them, for example when you edit the title.
- When you disconnect, DevWeave stops listening and keeps what it knows. Delete the webhook at GitHub as well.

## If nothing shows up

On GitHub, open the webhook and look at **Recent Deliveries**. DevWeave answers each message with a sentence.

| Answer | What it means |
| --- | --- |
| 200 | Taken. For a pull request it also says how much work it names, whether titles are read, and whether the branch name or the title did not pass the content policy. |
| 202 | Understood, but not needed: another kind of message, or a pull request from a fork. |
| 401 | The secret is missing or wrong. Set the repository up again and paste the new secret. |
| 404 | The address is wrong, or the repository was disconnected in DevWeave. |
| 413 | The message is too long. Choose only the three events above. |
| 422 | The webhook belongs to another repository than the one you connected. |

## For whoever runs the server

- GitHub has to reach `POST /tenants/{tenantId}/projects/{projectId}/repositories/{id}/github` over HTTPS. The route is open to anybody; only a message signed with the repository's own secret is read.
- Secrets are encrypted (AES-GCM) with a key made from `Auth:SigningKey` and kept in Postgres, not in a vault. This is a waiver in `docs/mvp-evidence-register.md` until 2027-03-10. If you change that key, every repository has to be set up again. Until then GitHub gets 401.
