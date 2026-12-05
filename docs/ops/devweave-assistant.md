# Operating the DevWeave assistant

The DevWeave assistant calls a model provider on the platform's own account and bills each workspace the provider
cost plus a margin. This note covers the foundation phase: settings, the connection test, pricing, billing, limits,
and the optional secondary (fallback) provider. The design is in [the proposal](../proposals/native-design-assistant.md).

## Provider keys

- **Primary (Anthropic).** Set `ANTHROPIC_API_KEY` in the API's environment (docker-compose passes it through from
  the host), or `Assistant__ApiKey`. Without a key, every call is refused with "No model provider key is configured
  on this DevWeave server" and nothing is sent or billed.
- **Secondary / fallback (OpenAI), optional.** Set `OPENAI_API_KEY`, or `Assistant__Secondary__ApiKey`. Only read,
  and only matters, when `Assistant:Secondary:Model` names a fallback model (see below). Without a key there, the
  fallback itself reports "not configured" if it is ever reached.

Neither key is stored in configuration files or the database.

## Automatic failover

When `Assistant:Secondary` names a model, every call tries the primary provider first. If the primary refuses for
**any** reason — no key, out of credit, rate limited, or down — DevWeave automatically retries the exact same request
on the secondary and bills whichever one actually answered. The caller never sees an error; Studio's connection test
and any later assistant feature built on `AssistantService.RunAsync` get a normal, successful answer instead. If the
secondary also fails, the error reported names both providers and why each failed.

This exists because the assistant going down with the primary provider (for example, the Anthropic account running
out of credit) would otherwise be a silent outage for every workspace. Remove the `Secondary` block, or leave its
`Model` empty, to disable failover and run on the primary alone, exactly as before this existed.

**Current state (2026-12-05): OpenAI is primary, Anthropic is secondary.** The Anthropic account has no credit yet, so
every call going through Anthropic first would fail and add a pointless round-trip before falling back; OpenAI is set
as `Provider`/`Model` so it answers directly, with Anthropic sitting in `Secondary` ready to take over automatically
if OpenAI ever has a problem. Once credit is added to the Anthropic account, swap `Provider`/`Model` and `Secondary`
back (Anthropic primary, OpenAI secondary) to restore the original intent — Claude as the main model, OpenAI as the
safety net.

## Model, prices and margin

Configuration section `Assistant` in `src/DevWeave.Api/appsettings.json`:

- `Provider` / `Model`: the primary, for example `anthropic` / `claude-sonnet-5`.
- `Secondary.Provider` / `Secondary.Model`: the fallback, for example `openai` / `gpt-4o-mini`. Optional.
- `RateCards`: the provider's list prices in USD per million tokens (input, output, five-minute cache writes, cache
  reads), each keyed by **both** `Provider` and `Model` and each with an `EffectiveFrom` date. A rate card written
  before DevWeave had a second provider, with no `Provider` key, still resolves as `anthropic` (the class default).
- `Margins`: the billing margin (0.10 = cost plus 10%), each with an `EffectiveFrom` date. One policy for every
  provider — margin is DevWeave's billing choice, not a property of what a call cost.

To change a price or the margin, **add** an entry with a new `EffectiveFrom`; never edit an existing one. Each call is
priced with the entries in force when it started, against whichever provider actually answered, and records which
rate card applied, so earlier usage is never repriced. Both the primary's and (if configured) the secondary's rate
card must exist before a call is made, or the call is refused up front rather than reaching a provider nobody has
priced.

Rates on file, taken from each provider's pricing page on 2026-12-04:

| Provider | Model | Input | Output | Cache write | Cache read |
| --- | --- | --- | --- | --- | --- |
| Anthropic | claude-sonnet-5 | $2.00 | $10.00 | $2.50 (5 min) | $0.20 |
| OpenAI | gpt-4o-mini | $0.15 | $0.60 | $0.15 (same as input; OpenAI does not charge extra to write a cache entry) | $0.075 |

Check the provider's own pricing page before changing models or adding a third provider.

## Where the money is recorded

Each call writes:

- an `assistant_usage` row: which provider and model actually answered, tokens of each kind, provider cost and billed
  amount (both in USD to six decimals), the margin, the rate card, the person, the project, the purpose, and —
  only when a failover happened — which provider was tried first and why it refused;
- two rows in the shared usage ledger (`usage_observations`, execution mode `DevWeaveManaged`): `assistant.tokens` and
  `assistant.billed_microusd` (millionths of a dollar, because that ledger keeps four decimal places);
- an audit record, `assistant.call.completed` (naming the provider, model and any failover), or `assistant.call.failed`
  when every configured provider refused (nothing is billed then).

Admins see the month in Studio under Settings › DevWeave assistant, including usage broken down by provider, or at
`GET /tenants/{tenantId}/assistant/usage?month=2026-12`.

## Limits

Each workspace has a monthly budget (default cap $20 until an admin sets one) and an optional daily limit per person.
At a limit the assistant stops (default) or keeps answering with a warning. Limits are checked before each call, so
calls already in flight can take a workspace slightly over its budget. Limits apply once per call regardless of which
provider ends up answering; a failover does not get its own separate budget.

## Settings and checks

Owners and Admins change the settings in Studio (Settings › DevWeave assistant) or with
`PUT /tenants/{tenantId}/assistant/settings`. "Test the assistant" sends one very short request through the full path,
priced and billed like any other; if it answers via the fallback, Studio says so. The assistant is off by default,
sees content up to Internal by default, and never sees Restricted content. Which providers are configured is an
operations decision (this file and `appsettings.json`), not a per-tenant setting; Studio shows it read-only.
