# ShopDesk Dashboard

An admin dashboard for a small shop: products, orders, and the four numbers an owner actually checks
every morning - revenue, orders today, what is waiting to be paid, and what is about to run out.

Server-rendered ASP.NET Core MVC, EF Core with SQLite, cookie authentication, and 10 integration tests
that run the real pipeline.

![Dashboard](docs/screenshots/dashboard.png)

## What it does

- **Dashboard** - revenue for the last 30 days, orders today, pending orders, low-stock count, a
  14-day revenue chart, best sellers, and the orders that need attention.
- **Products** - search by name or SKU, create, edit, deactivate, and a per-product low-stock level.
- **Orders** - filter by status, open an order, and move it through `Pending -> Paid -> Shipped` or
  cancel it. Illegal transitions are refused, and cancelling puts the items back in stock.
- **Roles** - staff can create and edit products and move orders; activating or deactivating a product
  is an admin-only action (`POST /Products/ToggleActive`), and the edit form no longer carries an
  `IsActive` field at all.

## Try it

Requires the [.NET 8 SDK](https://dotnet.microsoft.com/download/dotnet/8.0).

```bash
git clone <repo-url> shopdesk-dashboard
cd shopdesk-dashboard
dotnet run --project src/ShopDesk.Dashboard
```

The app starts on <http://localhost:5100> (the port is in `Properties/launchSettings.json`), creates
`dashboard.db`, applies the migration and seeds demo data.

A local run seeds two accounts. Their passwords are the development defaults
`Owner#12345` / `Staff#12345`; the login page does not print them.

A deployed instance is different on purpose: the seed takes its passwords from configuration
(`Seed:AdminPassword`, `Seed:StaffPassword`, `Seed:DemoPassword`) and, when they are missing, generates
random ones and logs a warning. No credentials are printed on the sign-in page.

### The public demo account

The hosted demo has a **read-only** account: `demo@shopdesk.local` / `Demo#12345` (set through
`Seed:DemoPassword`). It is published on purpose: the account can read every page and change nothing.
It carries the `Viewer` role, which passes every `GET` and fails every write: creating or editing a
product, moving an order, and activating a product all redirect to `/Account/Denied`. The write
actions require the `CanWrite` policy (Admin or Staff), so a viewer cannot change anything even by
posting a form directly. The admin and staff passwords stay in the deployment environment.

## Screenshots

| Orders | Products |
| --- | --- |
| ![Orders](docs/screenshots/orders.png) | ![Products](docs/screenshots/products.png) |

## How it is built

```
src/ShopDesk.Dashboard/
├── Controllers/     Account (cookie auth), Home (dashboard), Products, Orders
├── Data/            DbContext, value converters, demo seed
├── Domain/          entities and the order state machine
├── Models/          view models and form models with validation
├── Services/        ReportingService - the numbers behind the dashboard
├── Migrations/      EF Core code-first migration
├── Views/           Razor views, one layout, no JavaScript framework
└── wwwroot/css/     hand-written stylesheet (no CDN, works offline)
```

The reports live in `ReportingService` rather than in the controller, so they can be tested directly
and reused by an export later.

## Tests

```bash
dotnet test
```

```
Passed!  - Failed: 0, Passed: 10, Skipped: 0, Total: 10
```

They are integration tests: real HTTP requests through the real middleware, against a private
in-memory SQLite database seeded exactly like a fresh clone. Covered:

- anonymous visitor is redirected to the login page
- wrong password returns `401` and does not create a session
- the seeded owner can sign in and see the dashboard
- the dashboard renders revenue from the seeded orders
- the revenue series always covers the requested window, in order
- creating a product shows it in the list; a negative price is rejected
- staff is refused a product deactivation (`/Account/Denied`)
- marking an order paid updates the database; an illegal transition leaves it unchanged

## Design notes

- **Money is stored in integer minor units** through an EF value converter, so SQLite never rounds a
  price. The C# model still uses `decimal`.
- **Timestamps are stored as UTC ticks.** SQLite cannot `ORDER BY` a `DateTimeOffset` column, and
  sorting in memory would hide that from the next person.
- **No JavaScript framework.** A dashboard for a shop with a slow connection should render from the
  server in one request; the chart is CSS bars, not a charting library.
- **The order state machine is explicit** (`Domain/OrderStatusTransitions.cs`), so a shipped order
  cannot go back to pending and a cancelled one cannot be paid.
- **Antiforgery tokens on every form** and `HttpOnly` cookies with `SameSite=Lax`.
- **Login failures return one message** whether the email exists or not.

## DevOps

Three ways to run it: `dotnet run`, Docker Compose, and the hosted demo. The pipeline builds and
tests the code, then builds the image, runs the container and checks it answers before anything is
published.

### Container

`Dockerfile` is a two-stage build: `sdk:8.0` compiles and publishes, `aspnet:8.0` runs it. The runtime
image installs `curl` for the health check, runs as the non-root `app` user (uid 1654), listens on
`ASPNETCORE_HTTP_PORTS` (8080 by default) and keeps the SQLite file under `/app/data`.

```bash
docker build -t shopdesk-dashboard .
docker run --rm -p 8080:8080 shopdesk-dashboard
```

`docker-compose.yml` runs the same image the way it is deployed: `Production` environment, demo seed
on, the database on the named volume `shopdesk-data` so it survives a container restart, a health
check against `/health`, and `restart: unless-stopped`.

```bash
docker compose up --build     # http://localhost:8080
docker compose ps             # STATUS shows (healthy) once the check passes
```

### Why the OS SQLite

The app references `Microsoft.EntityFrameworkCore.Sqlite.Core` plus `SQLitePCLRaw.provider.sqlite3`
and calls `SQLitePCL.raw.SetProvider(...)` at startup, so it uses the SQLite library that ships with
the operating system instead of the bundled native build. Reason: the bundled
`SQLitePCLRaw.lib.e_sqlite3` is flagged by `dotnet list package --vulnerable` (CVE-2025-6965, high)
and has no patched release, while the OS package gets security updates. The runtime image installs
`libsqlite3-0` and links `libsqlite3.so` to it. `xunit` is on 2.9.2 for the same reason: 2.5.3 pulled
`System.Net.Http` 4.3.0 and `System.Text.RegularExpressions` 4.3.0, both flagged as vulnerable.

### Health endpoints

- `GET /health` - liveness: the process is up. Returns `200 healthy`.
- `GET /health/ready` - readiness: the database answers. Returns `200 ready`, or `503` when it does not.

Both are anonymous on purpose: a probe should not need a login.

### Pipeline

`.github/workflows/ci.yml` runs on every push to `main`, every pull request and on demand:

| job | what it does |
| --- | --- |
| `build + test` | `dotnet restore` -> Release build -> `dotnet test` (the 10 integration tests) |
| `docker image` | builds the image with Buildx, **runs the container and waits for `/health`**, checks `/health/ready` and that `/Account/Login` returns `200`, dumps the container logs and fails the build if it never becomes healthy; then, on `main` only, pushes `ghcr.io/youssefaxiom/shopdesk-dashboard:latest` and `:<commit-sha>` |

The image job depends on the test job, so a red test blocks the image. Build cache is shared through
the GitHub Actions cache, so a rebuild after a code change reuses the NuGet and layer cache.

### Deployment

`render.yaml` describes a free Render Docker web service (Frankfurt) that builds this repository's
`Dockerfile`, deploys on every push to `main`, and waits for `/health` before it starts routing
traffic. The image is the same one the pipeline builds and smoke-tests.

Live: **https://shopdesk-dashboard.onrender.com** - the login page answers 200, `/health` and `/health/ready` both answer 200, and the seeded owner account signs in and renders the dashboard.

Free-tier facts, stated plainly: the instance sleeps after about 15 minutes without traffic, so the
first request afterwards takes ~30-60 seconds; and the free plan has no persistent disk, so the SQLite
file is rebuilt from the seed on every deploy or restart. That is fine for a demo and not fine for a
real shop, which needs a managed database and a paid instance that does not sleep.

## Related

- [shopdesk-api](https://github.com/YoussefAxiom/shopdesk-api) - the same domain as a JSON API with
  JWT auth, built separately. This dashboard talks to its own database; wiring it to that API is the
  next step, not a claim in this README.

## Review fixes

An independent review of this code raised 17 findings. What each one became:

| # | Finding | Fix | Pinned by |
| --- | --- | --- | --- |
| 1 | Revenue included pending orders | only `Paid` and `Shipped` count as revenue (`ReportingService.CountsAsRevenue`) | `Pending_orders_are_not_counted_as_revenue` |
| 2 | Window was 31 days | the window is 30 shop days, today included | `The_window_is_thirty_shop_days_including_today` |
| 3 | "Orders today" used UTC | shop timezone from `Shop:TimeZone` (`ShopClock`) | `Orders_today_follows_the_shop_timezone_not_utc` |
| 4 | Staff could change `IsActive` through the edit form | the form no longer carries it; activation is an `AdminOnly` action (`/Products/ToggleActive`) | `Staff_cannot_toggle_a_product` |
| 5 | Stock was restored on cancel but never taken on create | `OrderService` takes stock when an order is created and `Order.StockDeducted` decides whether a cancel restores it | `Creating_an_order_takes_stock_out`, `Cancelling_an_order_that_never_took_stock_does_not_invent_inventory` |
| 6 | No concurrency guard on status changes | `Order.Version` is a concurrency token; a lost update returns a "changed by someone else" message | `Cancelling_puts_the_stock_back_exactly_once` |
| 7 | Session cookie not `Secure` behind the proxy | `ForwardedHeaders` + `SecurePolicy.Always` outside development + HSTS + `UseHttpsRedirection` | manual check on the deployment |
| 8 | No security headers | `X-Content-Type-Options`, `X-Frame-Options`, `Referrer-Policy`, `Content-Security-Policy` | manual check on the deployment |
| 9 | The live demo printed an admin password on the login page | the hint is gone; production passwords come from configuration or are random, and the public demo is a read-only `Viewer` account | `The_demo_account_can_read_the_dashboard_products_and_orders`, `The_demo_account_cannot_create_a_product`, `The_demo_account_cannot_change_an_order_status` |
| 10 | No limit on password guessing | per-email lockout after 5 failures + a 20-per-5-minutes rate limit on `/Account/Login` | `Five_wrong_passwords_lock_the_account_for_a_while` |
| 11 | Orders list silently truncated at 100 | real paging, 25 per page, with counts | `Orders_are_paged_instead_of_truncated` |
| 12 | Best sellers covered all time | they cover the same 30-day window as the revenue KPI | `Best_sellers_ignore_orders_outside_the_window` |
| 13 | Banker's rounding on money | `Money.Round` rounds halves away from zero, used everywhere money is rounded | `Money_rounds_half_away_from_zero` |
| 14 | A duplicate SKU could surface as a 500 | the unique index violation is turned into a form error | manual check (race window is not testable in-process) |
| 15 | Thin numeric coverage | the tests above plus the existing 10 | `dotnet test` |
| 16 | Workflow had default token permissions and floating action tags | `permissions: contents: read` at workflow level, `packages: write` only on the image job, every action pinned to a commit SHA | the workflow file itself |
| 17 | Anything not fixed | see the two notes below | this table |

Not fixed, on purpose:

- **Rate limiting is per process.** The lockout lives in memory, which is correct for the single free
  instance this app runs on and wrong the moment it scales out; that needs a shared store.

## Scope and honesty

This project was built while working through the Back End C# track (C# advanced, LINQ, EF Core, MVC).
It is a working application, not a finished product: there is no multi-shop tenancy, no audit log, no
barcode scanning, and the seed data is invented. Everything in this README was run and checked; the
limitations are listed on purpose.
