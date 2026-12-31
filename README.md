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
- **Roles** - staff can work with products and orders; only an admin can deactivate a product.

## Try it

Requires the [.NET 8 SDK](https://dotnet.microsoft.com/download/dotnet/8.0).

```bash
git clone <repo-url> shopdesk-dashboard
cd shopdesk-dashboard
dotnet run --project src/ShopDesk.Dashboard
```

The app starts on <http://localhost:5100> (the port is in `Properties/launchSettings.json`), creates
`dashboard.db`, applies the migration and seeds demo data.

| account | password | role |
| --- | --- | --- |
| `owner@shopdesk.local` | `Owner#12345` | Admin |
| `staff@shopdesk.local` | `Staff#12345` | Staff |

These are documented demo credentials for a local database, not secrets. Change or remove them before
any real deployment.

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

## Deploy

`render.yaml` deploys the Docker image with `ASPNETCORE_ENVIRONMENT=Production` and the demo seed
switched on. On the free tier the instance sleeps and the SQLite file resets on restart - acceptable
for a demo because the seed runs at startup, not acceptable for a real shop, which needs a managed
database and a persistent plan.

## Related

- [shopdesk-api](https://github.com/YoussefAxiom/shopdesk-api) - the same domain as a JSON API with
  JWT auth, built separately. This dashboard talks to its own database; wiring it to that API is the
  next step, not a claim in this README.

## Scope and honesty

This project was built while working through the Back End C# track (C# advanced, LINQ, EF Core, MVC).
It is a working application, not a finished product: there is no multi-shop tenancy, no audit log, no
barcode scanning, and the seed data is invented. Everything in this README was run and checked; the
limitations are listed on purpose.
