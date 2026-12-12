# ADR-006: A platform dashboard of names and figures

Status: Accepted by the Product Owner on 2026-12-12. Built in steps; see the order at the end.  
Date: 2026-12-12  
Deciders: Product Owner and Architecture, because it adds a view across tenants.  
Review date: 2027-03-10, or after four weeks of use, whichever comes first.  
Serves: SRS TEN-009 and GOV-011 (no standing access to a tenant's content).

## Context

Owner Studio shows one tenant to the people of that tenant. Whoever runs the platform has no place to see which tenants and
projects exist and whether they are healthy. The Product Owner asked for one, and decided two things: the platform's role is
**only to see and monitor whether each tenant's projects are working for their owners**, and it is shown **names and figures,
not tenants' content**.

## Decision

1. **Who.** A person is a platform administrator only if the server's own configuration names them. Sign-in through an identity
   provider is required where the dashboard is turned on. The dashboard is off unless both are in place.
2. **The role only watches.** On a tenant's work a platform administrator has no action: nothing to approve, change, stop,
   suspend or assign, and no say in any decision.
3. **What it shows,** to answer one question per project: is it working for its owner?

   | Part | Shows |
   | --- | --- |
   | Tenants | name, date registered, number of members, last activity |
   | Projects | per tenant: name, whether a plan is locked, open and stuck work, decisions waiting for the owner and for how long, when an agent was last heard from, work finished in the last 30 days |
   | Usage | per tenant, the last 30 days |
   | Health | deployed version, messages that cannot be delivered |

4. **What it never shows.** Requirements, designs, plans, work text, agent messages, evidence, documents, names or addresses
   of a tenant's members, repository names, or any secret. To see a tenant's content, the platform needs the time-limited
   permission that the tenant grants today (TEN-009); the dashboard gives no shortcut.
5. **How it reads.** Tenant data stays separated in the database. The dashboard reads under its own database role, which is
   granted only the columns the figures are made of (names, states and times), and may not write. The database itself refuses
   it anything else. No general bypass of the separation is added.
6. **Recorded.** Each view is written to the audit record, and a tenant's Owner can see that the platform looked at its figures.
7. **In Studio.** A separate area, Platform, that only a platform administrator sees. It is not mixed into the tenant's areas.

## Consequences

The operator can see growth, stuck projects and delivery problems without opening anybody's work. A project name is the one
piece of a tenant's own words shown; it is kept because figures without a name cannot be acted on.

## To settle before building

- **Platform-wide maintenance.** Today the same role also publishes item types, relation types and commercial plans, which
  change no tenant's work. Either it stays with the named people as a separate duty, or it moves to a second role. Proposed:
  keep it with them for now.
- One platform administrator, or several.
- What "not working" means first, so the first screen lists those projects: nothing heard from an agent for days, work stuck,
  or decisions waiting too long.

## Order of building

1. Naming platform administrators on the server, and requiring identity provider sign-in for the role.
2. The read-only source and its database role, with tests that no content can be read through it.
3. The Platform area: tenants, then projects, then usage and health.
4. The record of views and what a tenant sees of it.
