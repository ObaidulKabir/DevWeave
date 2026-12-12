# ADR-006: A platform dashboard of names and figures

Status: Proposed. Nothing in it is built.  
Date: 2026-12-12  
Deciders: Product Owner and Architecture, because it adds a view across tenants.  
Review date: 2027-03-10, or after four weeks of use, whichever comes first.  
Serves: SRS TEN-009 and GOV-011 (no standing access to a tenant's content).

## Context

Owner Studio shows one tenant to the people of that tenant. Whoever runs the platform has no place to see which tenants and
projects exist and whether they are healthy. The Product Owner asked for one, and decided that it shows **names and figures,
not tenants' content**.

## Decision

1. **Who.** A person is a platform administrator only if the server's own configuration names them. Sign-in through an identity
   provider is required where the dashboard is turned on. The dashboard is off unless both are in place.
2. **What it shows.**

   | Part | Shows |
   | --- | --- |
   | Tenants | name, date registered, number of members, last activity |
   | Projects | per tenant: name, whether a plan is locked, numbers of open and stuck work |
   | Usage | per tenant, the last 30 days |
   | Health | deployed version, messages that cannot be delivered |

3. **What it never shows.** Requirements, designs, plans, work text, agent messages, evidence, documents, names or addresses
   of a tenant's members, repository names, or any secret. To see a tenant's content, the platform needs the time-limited
   permission that the tenant grants today (TEN-009); the dashboard gives no shortcut.
4. **Read only.** Suspending a tenant, assigning a commercial plan and other actions are separate later decisions.
5. **How it reads.** Tenant data stays separated in the database. The dashboard reads through one narrow, read-only source
   that returns only the figures above, under its own database role. No general bypass of the separation is added.
6. **Recorded.** Each view is written to the audit record, and a tenant's Owner can see that the platform looked at its figures.
7. **In Studio.** A separate area, Platform, that only a platform administrator sees. It is not mixed into the tenant's areas.

## Consequences

The operator can see growth, stuck projects and delivery problems without opening anybody's work. A project name is the one
piece of a tenant's own words shown; it is kept because figures without a name cannot be acted on.

## To settle before building

1. One platform administrator, or several, and whether any of them is read only.
2. Which figure is needed most, so the first screen answers it.

## Order of building, once accepted

1. Naming platform administrators on the server, and requiring identity provider sign-in for the role.
2. The read-only source and its database role, with tests that no content can be read through it.
3. The Platform area: tenants, then projects, then usage and health.
4. The record of views and what a tenant sees of it.
