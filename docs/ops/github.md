# Connect a project to GitHub

GitHub can tell DevWeave what happens to a project's pull requests. People then see, next to each piece of work, whether its tests pass and whether it is merged, and agents are told the same. DevWeave receives names, numbers, states and links. It never reads code, and it needs no access to your GitHub account.

## Set it up

You need to be an Owner or Admin of the project in DevWeave, and an admin of the repository on GitHub.

1. In Studio, open **Source control**, write the repository as `owner/name` and press **Connect**.
2. Studio shows an address and a secret. Open the link it gives you, and paste both into the new webhook.
3. Choose content type `application/json`, then **Let me select individual events**: *Pull requests*, *Check runs*, *Statuses* and *Pushes*.
4. Press **Add webhook**. GitHub writes at once, and Studio says **It works**.

The secret is shown once. If you lose it, or somebody saw it, press **Set it up again**: the address stays the same, the old secret stops working, and you paste the new one into the webhook.

A project can have up to 20 repositories. If two projects share one, connect it in both and add two webhooks.

Each connected repository is also an entry in the workspace's integration registry, with provider `github`, scope `project:{projectId}/repo:{owner/name}` and credential reference `repository-connection:{connectionId}`. Its allowed metadata fields list what DevWeave may take from GitHub's messages. **Disconnect** disconnects the entry too, and **Set it up again** connects it again and rotates its credential reference. The reference stays the same text, because the secret still lives on the same connection; the entry's update time and the audit log show the rotation.

## What DevWeave may read

Under each repository, **Read pull request titles** decides whether DevWeave keeps pull request titles and finds work by them. It is off for every new connection, because people write anything in a title. Only a project Owner or Admin can change it, and each change is in the audit log (`project.repository.allowed_data_changed`). When you turn it off, the titles DevWeave kept are emptied at once.

| Always taken from GitHub | Only with **Read pull request titles** |
| --- | --- |
| `pull_request.number`, `pull_request.state`, `pull_request.head.ref` (the branch name), `pull_request.head.sha`, `pull_request.updated_at`, `check_run.name`, `check_run.status`, `check_run.conclusion`, `check_run.html_url`, `status.context`, `status.state`, `status.target_url`, `push.ref` (the branch name), `push.after`, `push.commits.id`, `push.commits.distinct`, `repository.pushed_at` | `pull_request.title` |

**Read the names of changed files** does the same for the names of the files a push changed (`push.commits.added`, `push.commits.modified`, `push.commits.removed`). It is off for every connection until somebody allows it. DevWeave needs the names to see whether an agent stays inside the scope of its lease. What is in the files is never sent or read. When you turn it off, the names DevWeave kept are taken out at once. What people write in a commit message is in GitHub's message as well; DevWeave does not read it.

The same list is in the repository's integration registry entry. The API is `PUT /tenants/{tenantId}/projects/{projectId}/repositories/{id}/allowed-data` with `{ "pullRequestTitles": true, "changedPaths": true }` or `false`. Without `changedPaths`, that choice stays as it is.

## Content policy

A branch name and a title are written by people, so they pass the same content policy as everything else DevWeave takes in, before anything is kept or work is looked for in them. Text with a secret in it (a key, a token, a password assignment, a database address) or with code in it (a diff, for example) does not pass.

- If the title does not pass, it is not kept, and work is found by the branch name only.
- If the branch name does not pass, neither the branch name nor the title is kept, and no work is found. Only the number and the state are kept.

Either way GitHub gets 200, and DevWeave's answer says what did not pass and why.

## Rules for agents

Under **Source control > Rules for agents** an Owner or Admin says how far each control goes: **Off**, **Watch** (DevWeave shows it and never blocks) or **Enforce**. Every project starts with everything off. A change needs a reason, makes a new version and is in the audit log; earlier versions stay readable. Agents read the rules with the tool `get_source_control_rules`.

| Control | Today |
| --- | --- |
| Push to the branch of the lease | Off or Watch. Every lease has a branch of its own, for example `devweave/W-12-1f3a9c2e`, and the agent is told it when it takes the lease. Watch notes a push for leased work that goes to another branch. GitHub does not say who is an agent, so a person's push for leased work can be noted too |
| Push only while holding a live lease | Off or Watch. Watch notes a push to the branch of a lease that ended more than two minutes before |
| Stay inside the scope of the lease | Off or Watch. Watch notes a push that changes files outside the ones the lease names. It needs the names of changed files, see below. Files that only came along with a merge do not count. When the scope is words instead of files and folders, DevWeave says that it cannot tell |
| Take change sets from GitHub | Off or Watch. DevWeave records each push to the branch of a lease as a change set, and says about a commit an agent reported whether GitHub confirmed it |
| Agents add repositories | Off, Watch or Enforce. Watch marks what an agent adds until somebody says it is right. With Enforce it waits until an Owner or Admin accepts it: no campaign starts from it and agents are not shown it. That also holds for repositories in a plan an agent proposed, after the plan is approved. What people add is never held back |
| The others | Not built yet. Studio says what each one needs |

The rules about pushes need **Pushes** ticked in the webhook. A webhook that was set up before 2026-12-11 does not have it: open it at GitHub and tick it. Studio says so when a rule is on and GitHub has not told about a push. While no rule about pushes is on, DevWeave keeps nothing of them, except when the last one came.

What breaks a rule is shown with the work it is about, under **Source control > Work**, and agents read it in `findings` of `get_work_status`. Nothing is blocked. The API is `GET /tenants/{tenantId}/projects/{projectId}/source-control/findings`.

The API of the rules is `GET` and `PUT /tenants/{tenantId}/projects/{projectId}/source-control/policy`.

## Ready to merge?

Under **Source control > Work**, DevWeave says for each open pull request from the branch of a lease whether everything it asks for is there:

| Asked | There when |
| --- | --- |
| The plan | The work is part of the current plan and nothing stopped it |
| The report | Its agent reported that it works, on the work package or on every work item it stands for |
| A person | Somebody accepted the newest commit |
| The rules | Nothing was noted about its pushes, when a rule about lease or scope is on. When DevWeave could not tell, this is not there either |

A push that broke a rule counts until a person accepts a newer commit, because DevWeave does not see whether the push was put right. Pull requests from other branches are people's own and are not listed.

GitHub does not wait for this answer. With the [GitHub App](github-app.md) of phase 3 the same answer becomes a check on the pull request. The API is `GET /tenants/{tenantId}/projects/{projectId}/source-control/merge-readiness`.

So the order is: review and test it, accept it in DevWeave, merge it on GitHub. A connected repository tells DevWeave about the merge, and it is shown beside what people recorded, also when the two do not agree.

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
