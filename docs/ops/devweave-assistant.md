# Operating the DevWeave assistant

The DevWeave assistant calls Claude on the platform's own model account and bills each workspace the provider cost
plus a margin. This note covers the foundation phase: settings, the connection test, pricing, billing and limits. The
design is in [the proposal](../proposals/native-design-assistant.md).

## Provider key

Set `ANTHROPIC_API_KEY` in the API's environment (docker-compose passes it through from the host), or
`Assistant__ApiKey`. The key is never stored in configuration files or the database. Without a key, every call is
refused with "No model provider key is configured on this DevWeave server" and nothing is sent or billed.

## Model, prices and margin

Configuration section `Assistant` in `src/DevWeave.Api/appsettings.json`:

- `Model`: `claude-sonnet-5`.
- `RateCards`: the provider's list prices in USD per million tokens (input, output, five-minute cache writes, cache
  reads), each with an `EffectiveFrom` date.
- `Margins`: the billing margin (0.10 = cost plus 10%), each with an `EffectiveFrom` date.

To change a price or the margin, **add** an entry with a new `EffectiveFrom`; never edit an existing one. Each call is
priced with the entries in force when it started, and records which rate card applied, so earlier usage is never
repriced. A model with no rate card is refused before any call is made.

The Sonnet 5 rates were taken from the provider's pricing page on 2026-12-04: $2 input, $10 output, $2.50 five-minute
cache writes, $0.20 cache reads. Check that page before changing models.

## Where the money is recorded

Each call writes:

- an `assistant_usage` row: tokens of each kind, provider cost and billed amount (both in USD to six decimals), the
  margin, the rate card, the person, the project and the purpose;
- two rows in the shared usage ledger (`usage_observations`, execution mode `DevWeaveManaged`): `assistant.tokens` and
  `assistant.billed_microusd` (millionths of a dollar, because that ledger keeps four decimal places);
- an audit record, `assistant.call.completed`, or `assistant.call.failed` when the provider fails (nothing is billed
  then).

Admins see the month in Studio under Settings › DevWeave assistant, or at `GET /tenants/{tenantId}/assistant/usage?month=2026-12`.

## Limits

Each workspace has a monthly budget (default cap $20 until an admin sets one) and an optional daily limit per person.
At a limit the assistant stops (default) or keeps answering with a warning. Limits are checked before each call, so
calls already in flight can take a workspace slightly over its budget.

## Settings and checks

Owners and Admins change the settings in Studio (Settings › DevWeave assistant) or with
`PUT /tenants/{tenantId}/assistant/settings`. "Test the assistant" sends one very short request through the full path,
priced and billed like any other. The assistant is off by default, sees content up to Internal by default, and never
sees Restricted content.
