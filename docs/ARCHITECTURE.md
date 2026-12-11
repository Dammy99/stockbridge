# Architecture

StockBridge connects one Shopify store and one ERP. Orders go from Shopify to the ERP; stock goes from the ERP to Shopify. This document explains how the parts fit together and why each design decision was made.

## Components

```mermaid
flowchart LR
    Shopify[Shopify or simulator] -- webhooks --> Api
    ERP[ERP or mock ERP] -- stock events --> Api
    Api[StockBridge.Api] -- store, then 200 --> DB[(PostgreSQL)]
    DB <-- claim with SKIP LOCKED --> Worker[StockBridge.Worker]
    Worker -- orders, cancels --> ERP
    Worker -- stock writes, bulk queries --> Shopify
    DB -- LISTEN/NOTIFY --> Dashboard[Blazor dashboard in the Api]
```

| Component | Responsibility |
| --- | --- |
| `StockBridge.Api` | Verifies and stores webhooks, serves the REST API and the Blazor dashboard, applies migrations on start |
| `StockBridge.Worker` | Processes the inbox and outbox, runs import and reconciliation jobs, schedules reconciliation, purges old payloads |
| `StockBridge.Core` | Domain model, message handlers, jobs and ports (`IStockBridgeDb`, `IShopifyClient`, `IErpClient`); no infrastructure dependencies |
| `StockBridge.Infrastructure` | EF Core persistence, queue claiming and processing, Shopify Admin GraphQL client, ERP HTTP client |
| `StockBridge.Simulator` | Stands in for Shopify in the demo: the Admin GraphQL operations StockBridge uses, signed webhooks, scenario endpoints |
| `MockErp.Api` | Stands in for the ERP: stock, sales orders, idempotency keys, failure modes, signed stock events |

## Main flows

**Order created.** Shopify sends `orders/create`. The Api checks the HMAC, stores the event in `inbox_messages` and answers `200`. The Worker reserves stock for each line and queues an ERP call in `outbox_messages` in the same transaction. The outbox dispatcher creates the ERP order with an idempotency key. The ERP answers with the stock sequence of each line; StockBridge marks the reservations as confirmed and releases them once an ERP stock snapshot includes them.

**Stock changed in the ERP.** The ERP sends a stock event with a sequence number. The Worker applies it only if the sequence is newer than the one it knows, computes the target for Shopify and writes it with compare-and-set.

**Shopify stock changed.** `inventory_levels/update` updates the observed Shopify quantity and schedules a drift check after a grace period. If the value still differs from the target and no stock write is pending, a drift record appears on the dashboard. Reconciliation corrects it.

**Reconciliation.** Every 15 minutes, or on demand, the Worker exports all variants through a Bulk Operation, recovers orders whose webhooks were lost, refreshes the ERP snapshot, compares stock and queues corrections.

## Decisions

### The ERP is the only writer of stock

Shopify subtracts stock itself when an order is placed and then sends `inventory_levels/update`. The payload carries no reason, so StockBridge cannot tell an order from a manual change. Mirroring those updates back to the ERP would subtract every order twice. StockBridge therefore never writes stock into the ERP; Shopify-side changes are reported as drift and corrected from the ERP.

### Reservations cover orders in flight

Between the moment Shopify accepts an order and the moment the ERP applies it, the ERP still reports the old quantity. Writing that quantity to Shopify would raise stock and allow overselling. The target written to Shopify is:

```text
target = ERP available − Σ quantity of reservations not yet included in the ERP snapshot
```

A reservation is "included" once the ERP snapshot sequence for its SKU reaches the sequence returned when the ERP applied the order. While any reservation for a SKU is still unconfirmed, stock pushes for that SKU wait; the confirmation queues a new push. If the ERP rejects an order permanently, its reservations are released.

### Compare-and-set on every stock write

`inventorySetQuantities` is called with `changeFromQuantity` set to the last quantity StockBridge observed, plus an `@idempotent` key. If a customer order lands between the read and the write, Shopify rejects the write as stale. StockBridge re-reads the quantity and retries a few times with a short delay, which gives the order's webhook time to arrive and create its reservation. After that it writes against the current value.

### Store first, process later

The Api never processes an event inside the HTTP request. It stores the event and answers in a few milliseconds, well inside Shopify's five-second timeout. Processing happens in the Worker, so a crash or a slow ERP loses nothing: the event stays in the inbox until it is handled.

Every outbound call goes through a transactional outbox: the handler that decides to call the ERP writes the outbox row in the same transaction as its own changes.

### Idempotency at every hop

| Hop | Mechanism |
| --- | --- |
| Shopify → StockBridge | Unique index on `X-Shopify-Webhook-Id`; a repeat increments a duplicate counter and is acknowledged |
| ERP → StockBridge | Unique delivery id from the ERP event id; stock snapshots are ordered by sequence |
| StockBridge → ERP | `Idempotency-Key` header derived from the order; the ERP replays the stored response, answers `409` while the first request is still running and `422` if the key is reused with a different body |
| StockBridge → Shopify | `@idempotent(key:)` on stock writes |
| Handlers | Each handler checks current state first, so running it twice changes nothing |

### No ordering is assumed

Shopify does not guarantee delivery order. StockBridge handles this in three ways:

- **One message per aggregate at a time.** Messages carry an aggregate key (`order:…`, `sku:…`). Claiming skips aggregates that already have a message in progress.
- **Stale events are skipped.** ERP snapshots are compared by sequence, Shopify observations by `updated_at`.
- **Early events are parked.** A cancellation that arrives before its order is parked and retried for up to ten minutes.

### Leased claiming instead of long transactions

Workers claim messages with a single `UPDATE … RETURNING` that marks rows `Processing` and sets `locked_until`. The claim statement runs under a transaction-scoped advisory lock, so claims are serialized and two claims never pick the same aggregate. Processing then runs without holding a database transaction during HTTP calls. If a worker dies, the lease expires and another worker picks the message up. Several Worker instances can run side by side.

### Failures are classified

| Failure | Handling |
| --- | --- |
| Network error, timeout, `408`, `409`, `425`, `429`, `5xx`, concurrency conflict | Retry with exponential backoff and jitter, up to 8 attempts, then dead letter |
| Other `4xx`, malformed payload | Dead letter at once |
| Event that depends on one not seen yet | Park and retry |

Dead letters are visible on the dashboard and can be retried one by one or all at once.

### Rate limits

Every GraphQL response carries `extensions.cost.throttleStatus`. The client keeps an estimate of the available budget, restores it at the reported rate, and waits before a request that would exceed it. A `THROTTLED` error becomes a transient failure with the computed delay. Large reads use Bulk Operations, which do not consume the per-request budget.

### Authentication with Shopify

Apps created in the Shopify admin are no longer possible, so StockBridge uses a Dev Dashboard app with the client credentials grant. The access token is cached and refreshed five minutes before its 24-hour expiry; a `401` invalidates it and retries once. Webhooks are verified with the same client secret.

### Two processes

Webhook responses must stay fast regardless of how much processing is queued. Splitting the Api and the Worker keeps them independent and lets them scale separately. The dashboard lives in the Api and refreshes through PostgreSQL `LISTEN/NOTIFY`, so no message broker is needed.

### Why PostgreSQL

One database provides the inbox, the outbox, the state, `SKIP LOCKED`-style claiming and change notifications with transactional guarantees. A separate broker would add a second source of truth and a distributed transaction problem the outbox exists to avoid.

### Layering

`StockBridge.Core` holds the domain and the use cases and talks to the outside through ports. It references EF Core's abstractions (`DbSet`) to keep queries simple, but nothing from Npgsql, ASP.NET Core or the hosts. Architecture tests in `tests/StockBridge.ArchitectureTests` fail the build if that changes.

## Data

| Table | Purpose |
| --- | --- |
| `inbox_messages` | Incoming events with delivery id, aggregate key, payload, status, attempts and lease |
| `outbox_messages` | Outgoing calls with idempotency key and the same processing fields |
| `product_mappings` | SKU to Shopify variant and inventory item; flags missing and duplicate SKUs |
| `stock_states` | Latest ERP snapshot and sequence, observed and expected Shopify quantity; optimistic concurrency on `xmin` |
| `reservations` | Stock held for orders the ERP has not confirmed |
| `orders`, `order_lines` | Order sync state and lines for analytics |
| `stock_drifts` | Unexplained Shopify-side differences |
| `job_runs` | Import and reconciliation runs |

Payloads of processed messages are purged after 30 days because orders contain personal data.

## Known limits

- One store and one location. Multi-location stock would add a location dimension to mappings, states and reservations.
- While an order is between Shopify and the ERP confirmation, StockBridge may show slightly less stock than the ERP has, never more. Underselling for a few seconds is the deliberate trade-off against overselling.
- A manual change in the Shopify admin is reverted by the next stock push for that SKU; it is recorded as drift only if no push follows within the grace period.

## Upgrading the Shopify API version

Shopify releases a new Admin API version every quarter and supports each for twelve months. The version is pinned in `Shopify:ApiVersion`. To upgrade: read the release notes for the operations in `ShopifyQueries.cs`, run the integration tests against the simulator, then check against a development store before changing the setting in production.
