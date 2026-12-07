# Connect a project to GitHub

GitHub can tell DevWeave what happens to a project's pull requests. People then see, next to each piece of work, whether its tests pass and whether it is merged, and agents are told the same. DevWeave receives names, numbers, states and links. It never reads code, and it needs no access to your GitHub account.

## Set it up

You need to be an Owner or Admin of the project in DevWeave, and an admin of the repository on GitHub.

1. In Studio, open **Settings > GitHub**, write the repository as `owner/name` and press **Connect**.
2. Studio shows an address and a secret. Open the link it gives you, and paste both into the new webhook.
3. Choose content type `application/json`, then **Let me select individual events**: *Pull requests*, *Check runs* and *Statuses*. Untick *Pushes*.
4. Press **Add webhook**. GitHub writes at once, and Studio says **It works**.

The secret is shown once. If you lose it, or somebody saw it, press **Set it up again**: the address stays the same, the old secret stops working, and you paste the new one into the webhook.

A project can have up to 20 repositories. If two projects share one, connect it in both and add two webhooks.

## How a pull request finds its work

Its branch name or its title has to contain the key of the work, in capitals or not: `feature/w-12-checkout` and `W-12: check out` both name `W-12`. One pull request can name several pieces of work. The description does not count, because people mention other work there. A key that is only letters, such as `login`, goes in brackets: `[login] Remember me`.

Agents are told what to write when they take work.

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
| 200 | Taken. For a pull request it also says how much work it names. |
| 202 | Understood, but not needed: another kind of message, or a pull request from a fork. |
| 401 | The secret is missing or wrong. Set the repository up again and paste the new secret. |
| 404 | The address is wrong, or the repository was disconnected in DevWeave. |
| 413 | The message is too long. Choose only the three events above. |
| 422 | The webhook belongs to another repository than the one you connected. |

## For whoever runs the server

- GitHub has to reach `POST /tenants/{tenantId}/projects/{projectId}/repositories/{id}/github` over HTTPS. The route is open to anybody; only a message signed with the repository's own secret is read.
- Secrets are encrypted with a key made from `Auth:SigningKey`. If you change that key, every repository has to be set up again. Until then GitHub gets 401.
