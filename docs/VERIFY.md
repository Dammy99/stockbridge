# Verification

Each acceptance scenario has an automated test and a manual check you can run in the demo. Start the demo with `docker compose up --build`, open <http://localhost:8080> and sign in with **Open the demo**.

| ID | Scenario | Automated test |
| --- | --- | --- |
| AC-1 | New order reaches the ERP, stock stays consistent | `OrderFlowTests.AC1_*` |
| AC-2 | ERP stock change reaches Shopify | `StockSyncTests.AC2_*` |
| AC-3 | Duplicate delivery is processed once | `OrderFlowTests.AC3_*` |
| AC-4 | Forged signature is rejected | `OrderFlowTests.AC4_*` |
| AC-5 | Orders wait while the ERP is down and arrive exactly once | `OrderFlowTests.AC5_*` |
| AC-6 | Bulk import of 10,000 variants | `CatalogImportTests.AC6_*` |
| AC-7 | Cancelled order is cancelled in the ERP, stock restored | `OrderFlowTests.AC7_*` |
| AC-8 | Burst of 500 orders, webhook p95 under 500 ms | `BurstTests.AC8_*` |
| AC-9 | Cancel delivered before its create | `OrderFlowTests.AC9_*` |
| AC-10 | Manual Shopify change shows as drift and is corrected | `ReconciliationTests.AC10_*` |
| AC-11 | Customer order lands between read and write | `StockSyncTests.AC11_*` |
| AC-12 | ERP timeouts do not create duplicate orders | `OrderFlowTests.AC12_*` |

Also covered: lost webhooks recovered by reconciliation, duplicate SKUs never written, API authentication, retrying a dead letter through the API, webhook registration in live mode, token refresh, and one end-to-end test on the full Aspire stack.

## Running the tests

```bash
dotnet test --solution StockBridge.slnx --filter-trait "Category=Unit" --filter-trait "Category=Architecture" --ignore-exit-code 8
dotnet test --solution StockBridge.slnx --filter-trait "Category=Integration" --ignore-exit-code 8
dotnet test --solution StockBridge.slnx --filter-trait "Category=Burst" --filter-trait "Category=E2E" --ignore-exit-code 8
```

Integration tests start PostgreSQL with Testcontainers and host the Api, the simulator and the mock ERP in process, so every HTTP call, signature and database transaction is real.

## Manual checks in the demo

**AC-1 · New order**
1. *Demo controls → New order.*
2. *Events*: `orders/create` is **Done**; the outbox shows `erp.create-order` **Done**.
3. *Inventory*: ERP and Shopify show the same, lower quantity; *Reserved* is empty again.

![Inventory](screenshots/inventory.png)

**AC-2 · ERP stock change**
1. *Demo controls → Change ERP stock*, choose a SKU, enter a value, press **Set**.
2. *Inventory*: Shopify shows the new value within a second.

**AC-3 · Duplicate delivery**
1. Place an order, then *Duplicate last webhook*.
2. *Events*: no new row; the original row shows **1** in *Duplicates*. *Overview → Duplicates ignored* goes up.

**AC-4 · Forged signature**
1. *Forged signature*.
2. Nothing new appears in *Events*. `http://localhost:8081/simulate/state` lists the delivery with status `401`.

**AC-5 · ERP down**
1. *ERP → Unavailable*, then place three orders.
2. *Events → Outbox*: `erp.create-order` stays **Pending** with growing *Attempts*.
3. *ERP → Off*: all three turn **Done**; `http://localhost:8082/api/orders` lists each order once.

**AC-6 · Bulk import**
1. *Jobs → Import catalog*.
2. The run succeeds with the number of variants and the flagged ones. The 10,000-variant case runs in `CatalogImportTests` against WireMock.

**AC-7 · Cancellation**
1. *Cancel latest order*.
2. The ERP order turns `Cancelled`; *Inventory* shows the quantity restored on both sides.

**AC-8 · Burst**
1. *Burst: 500 orders / 60 s*.
2. *Overview*: *Queue depth* rises and drains; *Sync lag* stays in seconds; *Dead letters* stays at 0.

**AC-9 · Out of order**
1. *Cancel before create*.
2. *Events*: `orders/cancelled` shows two or more attempts (it was parked) and ends **Done**; the order is cancelled in the ERP.

**AC-10 · Drift**
1. Pick a SKU nobody orders, then *Admin stock change −5*.
2. After about 30 seconds *Inventory* shows an open drift.
3. *Jobs → Reconcile now*: the drift is reported and corrected; Shopify matches the ERP again.

![Jobs](screenshots/jobs.png)

**AC-11 · Compare-and-set**
Covered by `StockSyncTests.AC11_*`: an order placed without webhooks changes Shopify behind StockBridge's back, the ERP stock changes, the first write fails the compare-and-set check, and the final stock is correct once the order arrives.

**AC-12 · ERP timeouts**
1. *ERP → Timeout*, then place an order. The ERP does the work but answers after 15 seconds; StockBridge times out and retries with the same idempotency key.
2. *ERP → Off*: the order exists once in `http://localhost:8082/api/orders`.

**Lost webhook**
1. *Order with lost webhook*: Shopify has the order, StockBridge never heard of it.
2. *Jobs → Reconcile now*: the summary says *1 missed order events recovered*; the order reaches the ERP.

![Event details](screenshots/event-details.png)
