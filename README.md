# StockBridge

StockBridge keeps a **Shopify** store and an **ERP** in sync. Orders flow from Shopify to the ERP, stock flows from the ERP back to Shopify, and nothing is lost or applied twice when webhooks arrive late, out of order, twice, or not at all.

Built with **.NET 11**, ASP.NET Core, EF Core, PostgreSQL, Blazor and Aspire. The whole demo, including a Shopify simulator and a mock ERP, starts with one command and needs no accounts.

![Overview dashboard](docs/screenshots/overview.png)

## What it does

- **Receives Shopify webhooks** (`orders/create`, `orders/cancelled`, `products/update`, `inventory_levels/update`), verifies the HMAC signature, deduplicates deliveries and stores each event before answering `200`.
- **Sends orders to the ERP** with idempotency keys, so a timeout and a retry never create a second ERP order.
- **Pushes ERP stock to Shopify** as *ERP available − stock reserved for orders the ERP has not confirmed yet*, written with Shopify's compare-and-set (`changeFromQuantity`), so a customer order that lands mid-write is never overwritten.
- **Detects drift**: a manual stock change in the Shopify admin shows up on the dashboard and is corrected by reconciliation.
- **Reconciles** every 15 minutes: re-reads the catalog through Bulk Operations, compares stock, and recovers orders whose webhooks never arrived.
- **Respects Shopify rate limits** by tracking the GraphQL cost budget and waiting before it runs out.
- **Dashboard** with live updates: event log with payloads and manual retry, inventory and drift, analytics with ABC classes, jobs, and demo controls that break things on purpose.

## Quick start

```bash
docker compose up --build
```

Open <http://localhost:8080> and click **Open the demo**. Then use **Demo controls** to place orders, cancel them, change stock in the "Shopify admin", send duplicate or forged webhooks, take the ERP down, or start a burst of 500 orders, and watch the other pages react.

| Service | URL |
| --- | --- |
| Dashboard and API | <http://localhost:8080> |
| API reference (Scalar) | <http://localhost:8080/scalar> |
| Shopify simulator | <http://localhost:8081/simulate/state> |
| Mock ERP | <http://localhost:8082/api/stock> |

With the .NET 11 SDK installed you can run the same stack through Aspire and get its dashboard with traces, logs and metrics:

```bash
dotnet run --project src/StockBridge.AppHost
```

## How it works

```mermaid
flowchart LR
    Shopify[Shopify or simulator] -- webhooks --> Api[StockBridge.Api<br/>webhooks, REST, dashboard]
    ERP[ERP or mock ERP] -- stock events --> Api
    Api -- store, then 200 --> DB[(PostgreSQL<br/>inbox, outbox, reservations)]
    DB <-- claim with SKIP LOCKED --> Worker[StockBridge.Worker<br/>handlers, outbox, reconciliation]
    Worker -- orders, cancels --> ERP
    Worker -- stock with compare-and-set, bulk import --> Shopify
```

Two processes share one database. The Api only verifies and stores; the Worker does all processing and every outbound call. The design decisions are explained in [docs/ARCHITECTURE.md](docs/ARCHITECTURE.md); the acceptance scenarios are in [docs/VERIFY.md](docs/VERIFY.md).

## Tech stack

| Layer | Technology |
| --- | --- |
| Platform | .NET 11, C# 15 |
| Web and API | ASP.NET Core 11, Minimal APIs, OpenAPI 3.2, Scalar |
| Dashboard | Blazor (Interactive Server), PostgreSQL `LISTEN/NOTIFY` for live refresh |
| Data | PostgreSQL, EF Core 11, Npgsql |
| Reliability | Inbox and transactional outbox, idempotency keys, leased message claiming |
| Orchestration | Aspire, Docker Compose |
| Observability | OpenTelemetry traces, metrics and logs |
| Tests | xUnit v3, Shouldly, NSubstitute, Testcontainers, WireMock.Net, ArchUnitNET, Aspire.Hosting.Testing |

## Project layout

```text
src/
  StockBridge.AppHost/          Aspire orchestration
  StockBridge.ServiceDefaults/  OpenTelemetry, health checks, resilience defaults
  StockBridge.Core/             domain model, use cases, ports (no infrastructure dependencies)
  StockBridge.Infrastructure/   EF Core, Shopify and ERP clients, queue processing
  StockBridge.Api/              webhooks, REST API, Blazor dashboard
  StockBridge.Worker/           inbox and outbox workers, jobs, scheduler
  StockBridge.Simulator/        Shopify simulator: Admin GraphQL subset, signed webhooks
  MockErp.Api/                  mock ERP with idempotency keys and failure modes
tests/
  StockBridge.Core.Tests/           unit tests
  StockBridge.ArchitectureTests/    layering rules
  StockBridge.IntegrationTests/     real PostgreSQL, all services in process
  StockBridge.E2ETests/             the whole Aspire stack
```

## Tests

Tests carry a `Category` trait so each run picks only what it needs.

```bash
dotnet test --solution StockBridge.slnx --filter-trait "Category=Unit" --filter-trait "Category=Architecture" --ignore-exit-code 8
dotnet test --solution StockBridge.slnx --filter-trait "Category=Integration" --ignore-exit-code 8
dotnet test --solution StockBridge.slnx --filter-trait "Category=E2E" --filter-trait "Category=Burst" --ignore-exit-code 8
```

Integration and end-to-end tests need Docker. `--ignore-exit-code 8` keeps projects without matching tests from failing the run.

## Continuous integration

`.github/workflows/ci.yml` builds the solution, checks formatting and runs the tests. It starts only by hand (**Actions → CI → Run workflow**) and asks which level to run: `unit`, `integration` or `full`.

Once the repository is public, Actions minutes are free; to run on every push, add these triggers next to `workflow_dispatch`:

```yaml
on:
  push:
    branches: [master]
  pull_request:
  workflow_dispatch:
    # inputs stay as they are
```

## Configuration

| Setting | Service | Purpose |
| --- | --- | --- |
| `ConnectionStrings__stockbridge` | Api, Worker | PostgreSQL database |
| `Shopify__Mode` | Worker | `Demo` (simulator) or `Live` |
| `Shopify__ShopDomain` | Worker | `your-store.myshopify.com` |
| `Shopify__ClientId`, `Shopify__ClientSecret` | Worker | Dev Dashboard app credentials |
| `Shopify__ClientSecret` | Api | verifies webhook signatures |
| `Shopify__LocationId` | Worker | numeric ID of the synced location |
| `Shopify__ApiVersion` | Worker | pinned Admin API version, default `2026-10` |
| `Shopify__RegisterWebhooksOnStart`, `Shopify__WebhookCallbackUrl` | Worker | registers the four webhooks on start |
| `Erp__BaseUrl` | Worker | ERP API |
| `Erp__WebhookSecret` | Api | verifies ERP stock events |
| `Dashboard__AdminPassword` | Api | enables sign-in with `Dashboard__AdminUser` (default `admin`) |
| `Dashboard__ApiKey` | Api | enables the `X-Api-Key` header for `/api` |
| `Dashboard__DemoMode` | Api | shows the one-click demo sign-in |
| `Sync__ReconcileInterval` | Worker | default `00:15:00` |
| `Sync__DriftGracePeriod` | Worker | how long a Shopify-side change may stay unexplained, default `00:00:30` |

Secrets belong in user-secrets or environment variables, never in `appsettings.json`.

## Connecting a real Shopify store

1. **Create a development store** in your Shopify Partner account, or use an existing test store.
2. **Create an app in the Dev Dashboard** (apps created directly in the Shopify admin are no longer possible). Grant the Admin API scopes `read_products`, `read_orders`, `read_inventory`, `write_inventory` and `read_locations`, release a version and install it on the store.
3. **Copy the client ID and client secret** from the app's settings. StockBridge exchanges them for an access token with the client credentials grant and refreshes the token before it expires after 24 hours.
4. **Find the location ID**: in the Shopify admin open *Settings → Locations*, pick the location, and take the number at the end of the URL.
5. **Expose the Api over HTTPS**, for example with Cloudflare Tunnel:

   ```bash
   cloudflared tunnel --url http://localhost:8080
   ```

6. **Configure the services** (Docker Compose override, environment variables or user-secrets):

   ```bash
   # Worker
   Shopify__Mode=Live
   Shopify__ShopDomain=your-store.myshopify.com
   Shopify__ClientId=...
   Shopify__ClientSecret=...
   Shopify__LocationId=123456789
   Shopify__RegisterWebhooksOnStart=true
   Shopify__WebhookCallbackUrl=https://<your-tunnel>/webhooks/shopify

   # Api
   Shopify__ClientSecret=...
   Dashboard__AdminPassword=...
   Dashboard__DemoMode=false
   ```

7. **Start the stack and run the import** from *Jobs → Import catalog*. The Worker logs the webhooks it registered.
8. **Place a test order** in the store. It appears under *Events* within seconds and reaches the ERP.

The mock ERP stays in place until you implement `IErpClient` for your ERP; the contract is in `src/StockBridge.Core/Abstractions/IErpClient.cs`.

## Moving to .NET 10 LTS

The code uses nothing that .NET 10 lacks. Change `TargetFramework` in `Directory.Build.props` to `net10.0`, set the SDK in `global.json` to `10.0.100`, and move the `11.x` Microsoft and EF Core packages in `Directory.Packages.props` to their `10.x` versions.

## License

[MIT](LICENSE)
