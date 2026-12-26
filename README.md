# Ledger

Ledger is a personal finance app built on **double-entry bookkeeping**. Every movement of money is a transaction made of two or more *postings* against accounts, and the postings of a transaction always add up to zero **in every currency**. Money is never created or lost, only moved.

It is a **.NET 10 modular monolith**: one deployable application made of independent modules. Each module has its own clean-architecture layers, its own PostgreSQL schema and EF Core migrations, and its own RabbitMQ queue. Modules only talk to each other through integration events, so any of them can later be moved into its own service.

> **Full documentation:** [documentation/README.md](documentation/README.md) covers the requirements, the decision log with trade-offs, the accounting model with worked examples, the message flows, problems found and fixed, and troubleshooting.

## Features

| Feature | How |
| --- | --- |
| Wallets | Create (with an opening balance and its date), rename, archive (only when empty) and delete (only without transactions). EUR, USD and ARS. |
| Fix balances | **Change the opening balance** (amount and date): the old one is reversed, never edited. **Adjust a wallet to its real balance**: the difference goes to *Balance adjustments*. |
| Dates | Every operation takes a **date and time** (stored in UTC, any offset accepted); future dates are rejected. |
| Income and expenses | Record money in or out of a wallet, optionally in a user-defined category. Without a category it goes to *Uncategorized* (expenses) or *Uncategorized income* (income). |
| Transfers | Between two of my wallets. Across currencies I type the amount received, and the ledger balances each currency through a *Currency exchange* account. A wallet can never go below zero. |
| Loans | Lend money from a wallet to a contact. The contact now owes me. |
| Existing debts | Record a debt from before using Ledger ("I already owed Sofi 50", or the other way round). It is neither income nor expense (it comes from *Opening balances*), is mirrored to linked users and is settled like any debt. |
| Corrections | **Edit, delete and restore** anything (income, expenses, transfers, loans, existing debts, splits, settlements) with a required reason. Nothing is edited in place: a reversal cancels the old version, so the history keeps everything and charts count only the current one. |
| Shared changes | Linked users involved **confirm** changes to what they share; whoever rejects keeps the old version and the operation is marked *disputed*. Paid debts change only after changing or undoing their payments. |
| Lock date | Close your books up to a date: nothing in that period can be recorded or changed (also by shared changes). Can be moved back. |
| Activity | Who changed, deleted or restored what, and why. |
| Splits | Split an expense among me and my contacts: equally, by amount or by percentage, with **any number of payers**. "A friend paid for me" is a split where the friend pays and I consume. |
| Tags | Private labels (e.g. a trip) for income, expenses and your part of a split, with what each one adds up to. |
| Installable app | The web app is a **PWA**: install it on the phone or desktop, it updates itself after deploys (with a prompt), opens offline with a notice, can **remember you on the device**, and supports **passkeys (Face ID)**. Rows open a detail pop-up and group their actions in a ⋯ menu; transaction filters live in a side panel. |
| Payments | Record that someone paid you (or you paid them) **any amount**: it pays your debts with them from the **oldest**, partially paying the next one; what you owe each other cancels out first, and paying more than what is owed becomes a debt the other way. Payments can be edited (re-applied) and deleted. Groups pay their suggested payments. |
| Cancelled debts | **Cancel** what is left of a debt you will not charge: no wallet changes, and it counts as an expense for whoever was owed and as income for whoever owed. Deleting the cancellation brings the debt back |
| Linked contacts | A contact with a registered user's email is linked. Debts are then mirrored into that user's books automatically, with contacts created for them. Money they paid or received waits in *Pending wallet assignments* until they choose the wallet. A contact that already has debts or groups can be linked too: the user accepts a **link request** (with a preview) and the shared history is copied into their books. |
| Summary | Per currency: wallets, owed to me, I owe, pending and **net**, with a breakdown per wallet and per person; plus the investments' market value and the **total**. |
| History | Transactions newest first, paginated, filterable by wallet, category, contact and date range. |
| Investments | Assets (shares, ETFs, crypto…) in any quote currency. **Buy** from a wallet (any currency), **sell** into a wallet and record holdings **already owned**; quantities with up to 12 decimals and unit prices with up to 8. The ledger records **cost** (average cost on sales, realized gains in *Investment gains*); holdings are valued at the latest **sell** price, which can be updated anytime without moving money. |
| Reports | Per period (month, year or custom) and currency: income vs expenses, spending by category, net worth over time (money and investments stacked), investments over time and balance per wallet. Charts in the web dashboard, tables in the console. |
| Monthly analysis | One month and currency: spending against the previous month and the recent average (also per category), savings and savings rate with a goal calculator, and what changed the net worth (savings, investments, other). |
| Audit | An **Excel** with every movement of a period, the balances of each wallet and the history of what was changed. It is prepared in the background and can be downloaded for 7 days. |

## Architecture

```text
Ledger.slnx
├── src
│   ├── BuildingBlocks                 Shared kernel (no business logic)
│   │   ├── Ledger.BuildingBlocks.Domain           DomainException, Currency, Money
│   │   ├── Ledger.BuildingBlocks.Application      CQRS interfaces (MediatR 12), validation, ICurrentUser, IEventBus
│   │   ├── Ledger.BuildingBlocks.Infrastructure   Module DbContext registration, outbox/inbox, RabbitMQ (MassTransit 8)
│   │   └── Ledger.BuildingBlocks.Presentation     ProblemDetails mapping, current user
│   ├── Modules
│   │   └── <Module>
│   │       ├── Ledger.Modules.<Module>.Domain          Entities and invariants
│   │       ├── Ledger.Modules.<Module>.Application     Commands, queries, handlers, validators, DTOs
│   │       ├── Ledger.Modules.<Module>.Infrastructure  DbContext, fluent configurations, migrations, consumers
│   │       ├── Ledger.Modules.<Module>.Contracts       Integration events: the only thing other modules may use
│   │       └── Ledger.Modules.<Module>.Presentation    Minimal API endpoints
│   ├── Ledger.Api        Host: composes the modules, JWT (Keycloak), OpenAPI + Scalar
│   ├── Ledger.Migrator   Applies the migrations of every module, then exits
│   └── Ledger.Console    Terminal client of the HTTP API (Keycloak login)
├── clients
│   └── web               Angular web client (Tailwind, EN/ES, light/dark) — see clients/web/README.md
├── tests
│   ├── Ledger.UnitTests           Domain rules and split math
│   ├── Ledger.ArchitectureTests   Module boundaries and layer rules (NetArchTest)
│   └── Ledger.IntegrationTests    Whole API with PostgreSQL and RabbitMQ in Testcontainers
└── infra/keycloak/ledger-realm.json   Realm imported at startup
```

### Modules

| Module | Schema | Owns | Listens to |
| --- | --- | --- | --- |
| Identity | `identity` | Users mapped from the Keycloak `sub` claim (internal user id) | — |
| Accounts | `accounts` | Chart of accounts: wallet accounts, categories, system accounts | User registered, wallet created/renamed/archived/deleted |
| Wallets | `wallets` | Wallets and a projection of their balance | Wallet balance changed |
| Transactions | `transactions` | The ledger: transactions, postings, wallet balances, pending wallet assignments | Accounts, contacts, ledger posting requested |
| Contacts | `contacts` | People of each user, linked to registered users by email | User registered, debt operation completed |
| Debts | `debts` | Loans, splits, settlements, who-owes-whom | Users, contacts, wallets, ledger posting completed/rejected |
| Investments | `investments` | Assets, holdings (quantity, cost basis, realized gains), trades and prices | Investment posting completed/rejected |
| Reports | `reports` | Reports requested as files (the ledger audit); the files are in an object storage | Ledger audit data ready/failed |

### How modules communicate

* **Outbox.** A module never publishes directly. `IEventBus.PublishAsync` stores the event in the module's `integration_outbox` table, in the same database transaction as the change. A background processor per module then sends it to RabbitMQ.
* **Inbox.** Each module has **one queue** (`ledger-<module>`) that holds all its consumers. Consumers derive from `ModuleConsumer`, which records the message id in the module's `inbox_messages` table in the same transaction as the handler's changes, so redelivered messages are ignored.
* **Eventual consistency.** Other modules learn about new data a few milliseconds later. Wallets expose `isReady` once the ledger knows them. A request that depends on data still being provisioned gets **503** with `Retry-After` (the console retries automatically). A wallet, category or contact used within milliseconds of being created can get a 404 from another module; retry shortly.
* **Asynchronous operations.** Loans, splits and settlements affect several users' books, so the API answers **202 Accepted** with an operation. Debts asks Transactions to post the entries (`LedgerPostingRequested`), and Transactions answers `LedgerPostingCompleted`, or `LedgerPostingRejected` (for example when a wallet does not have enough money). Poll `GET /api/debts/operations/{id}`.

### Key modelling decisions

* **Wallet ↔ account.** Each wallet is backed by an Asset account in the ledger. The wallet balance is the sum of that account's postings, and the Wallets module keeps a projection for display and rules.
* **Currency per posting.** Categories and debt accounts accept any currency, while wallets hold one. Totals are shown per currency, with no conversion.
* **Debts use a counterparty.** Each user has one *Owed to me* (asset) and one *I owe* (liability) account. Every posting on them carries a `CounterpartyId`: a contact's person id. What a person and I owe each other cancels out by itself. Lending 200 to Pedro is `Bank −200 / Owed to me [Pedro] +200`.
* **Person ids.** A registered user's person id is their user id. A person who is not registered gets an id when they are first added as a contact. A contact can be linked to a user later while it is not used in any debt, or with a link request they accept.

## Getting started

### Prerequisites

* [.NET 10 SDK](https://dotnet.microsoft.com/download)
* Docker (with Compose)
* Optional: `dotnet tool install --global dotnet-ef` to create migrations
* VS Code with the C# extension, to use the debug configurations

### Option A: run and debug from VS Code (recommended for development)

1. Open the folder in VS Code.
2. Pick one of these launch configurations and press F5:
   * **API + Console**: starts PostgreSQL, RabbitMQ and Keycloak (`docker compose up -d --wait`), applies the migrations, builds, then debugs the API and the console together.
   * **API**: same, API only. It opens Scalar at `http://localhost:5209/scalar`.
   * **Console** or **Migrator**: on their own. **Console alone needs the API to be running already.**

Without VS Code:

```bash
docker compose up -d --wait postgres rabbitmq keycloak
dotnet run --project src/Ledger.Migrator
dotnet run --project src/Ledger.Api --launch-profile http     # http://localhost:5209
dotnet run --project src/Ledger.Console                       # in another terminal
```

### Option B: everything in containers

```bash
docker compose --profile full up -d --build
```

The migrator container runs once, then the API starts on `http://localhost:8081` (Scalar at `/scalar`) and the web app on `http://localhost:4201`. To debug it, use the **Docker: attach to API** launch configuration (the image ships `vsdbg`).

### Local services

| Service | URL | Credentials |
| --- | --- | --- |
| API (IDE) / API (container) | http://localhost:5209 / http://localhost:8081 | Keycloak login |
| Web app (`ng serve`) / (container) | http://localhost:4200 / http://localhost:4201 | Keycloak login |
| Keycloak | http://localhost:8080 | admin / admin |
| RabbitMQ management | http://localhost:15672 | guest / guest |
| PostgreSQL | localhost:5432, database `ledger` | postgres / postgres |

The `ledger` realm is imported on Keycloak startup with two users, **alice / alice** and **bob / bob**. Use both to try linked contacts: log in once as each of them, then add the other as a contact using their email (`bob@ledger.local`). Clients: `ledger-api` (the token audience), `ledger-console` (PKCE, loopback redirect on port 7890), `ledger-web` (PKCE, ports 4200/4201) and `ledger-scalar`.

## HTTP API

All endpoints need a Keycloak access token. Explore them with Scalar at `/scalar` (Development).

| Method | Route | Description |
| --- | --- | --- |
| GET | `/api/me` | Current user (its `personId` identifies "me" in splits) |
| GET/POST/PATCH/DELETE | `/api/wallets`, `/api/wallets/{id}`, `POST /api/wallets/{id}/archive` | Wallets |
| GET/POST/PATCH | `/api/categories`, `POST /api/categories/{id}/archive` | Income and expense categories |
| GET | `/api/transactions?page&pageSize&walletId&categoryId&contactId&tagId&from&to` | History, newest first |
| GET | `/api/transactions/{id}` | One transaction with its postings |
| POST | `/api/transactions/income`, `/expense`, `/transfer` | Record money in, out, or between wallets |
| GET/PUT | `/api/transactions/opening-balance/{walletId}`, `/api/transactions/opening-balance` | Read or replace a wallet's opening balance (PUT needs a `reason`) |
| POST | `/api/transactions/balance-adjustment` | Set a wallet to its real balance |
| GET | `/api/summary` | Totals per currency, per wallet and per person |
| GET | `/api/reports?from&to&currency&timeZone` | Figures for charts (daily up to 62 days, monthly above); each bucket has the net worth and its parts (wallets, owed to me, I owe) |
| GET | `/api/analysis?month&currency&timeZone` | A month (`yyyy-MM`) against the previous one and the average of up to 3 complete months: spending per day and category, and the savings of 12 months |
| GET/POST | `/api/pending-assignments`, `/{id}/assign` | Choose the wallet for money others recorded for me |
| GET/POST | `/api/contacts`, `/{id}/link` | Contacts (linking a used contact sends a link request) |
| GET/POST/DELETE | `/api/contacts/link-requests`, `/{id}/accept`, `/{id}/reject`, `DELETE /{id}`; GET `/api/debts/link-requests/{id}/preview` | Link requests and their preview |
| GET/POST/PUT/DELETE | `/api/tags`, `/{id}` | My private tags with their totals |
| PUT | `/api/transactions/{id}/tags` | Replace the tags of an income, expense or split (`tagIds`) |
| GET | `/api/debts?includeSettled` | My debts (amount, paid, offset, cancelled, remaining) and what is left per contact |
| POST | `/api/debts/loans`, `/api/debts/splits`, `/api/debts/initial`, `/api/debts/payments` | Asynchronous: `202` plus an operation |
| POST | `/api/debts/payments/preview` | What a payment (or an edit of one) would pay: debts paid, what is left, extra, balance after |
| GET | `/api/debts/{id}/payments` | The payments that paid (part of) a debt, and its cancellation |
| POST | `/api/debts/{id}/cancel` | Cancel what is left of a debt without touching a wallet (asynchronous) |
| GET | `/api/debts/operations/{id}` | An operation: `Pending`, `Completed`, `Rejected` (with the reason), `Superseded` or `Deleted` |
| PUT/DELETE | `/api/transactions/{id}`, POST `/api/transactions/{id}/restore` | Correct, delete or restore a transaction (with a `reason`) |
| GET | `/api/transactions/{id}/history`, `/api/transactions/activity` | Versions of a transaction; my recent changes |
| GET/PUT | `/api/settings/books-lock` | Lock date |
| GET | `/api/debts/operations?kind&personId&includeHistory`, `/{id}/history` | Loans, splits, settlements and existing debts, and their versions |
| PUT/DELETE | `/api/debts/operations/{id}`, POST `/{id}/restore` | Request a change (linked users confirm it) |
| GET/POST | `/api/debts/changes`, `/{id}/accept`, `/{id}/reject`; GET `/api/debts/activity` | Review changes; shared activity |
| GET/POST/PUT | `/api/investments/assets`, `/{id}`, POST `/{id}/archive`, GET/POST `/{id}/prices` | Assets with holdings and valuation; prices |
| POST | `/api/investments/trades/buy`, `/sell`, `/opening` | Asynchronous: `202` plus a trade |
| GET | `/api/investments/trades?assetId&page`, `/{id}`, `/api/investments/summary`, `/api/investments/report?from&to&currency&timeZone` | Trades; totals per currency; value over time |
| GET/POST/DELETE | `/api/report-files`, `/{id}`, GET `/{id}/content` | Reports as files (the ledger audit in Excel). Asynchronous: `202` plus a report to poll, then download it |

Errors are RFC 7807 problem details. Business rule violations return `400` with a `code`, for example `ledger.insufficient_funds`.

## Web client

`clients/web` is an Angular app covering every feature, in English and Spanish, with light and dark themes, on desktop and mobile. How to run, debug, theme, translate and test it: [clients/web/README.md](clients/web/README.md). In VS Code, **API + Web** debugs both.

## Console client

`Ledger.Console` is a client of the HTTP API. On start it opens the browser on the Keycloak login page (authorization code + PKCE) and receives the result on `http://127.0.0.1:7890/callback/`. Then it waits up to 30 seconds for the API (`/health`); if the API is not running it tells you how to start it. Menus: summary, wallets, transactions, categories, contacts, tags, debts and splits, investments, pending wallet assignments and reports (with the monthly analysis and the audit in Excel). Every operation asks "When" (ENTER = now). The API URL and Keycloak settings are in `src/Ledger.Console/appsettings.json` (use `Api__BaseUrl=http://localhost:8081` for the containerised API).

## Tests

```bash
dotnet test Ledger.slnx
```

* **Unit**: transaction balancing per currency, overdraft, split math (rounding, multiple payers, simplification), wallet and contact rules, ledger legs.
* **Architecture**: a module only references other modules' `Contracts`, the Domain is free of EF, MassTransit and ASP.NET, Application does not depend on infrastructure, and contracts are immutable.
* **Integration** (needs Docker): the real API with PostgreSQL and RabbitMQ in Testcontainers, and a test authentication scheme in place of Keycloak. It covers transfers and overdraft, a split mirrored to a linked user and settled, a rejected loan, group simplification and settlement, and investments (buy, sell, prices, cross-currency, already owned).

## Deployment

* **Now (proof of concept): one VPS** (Hetzner CX23) with Docker Compose: Caddy (Let's Encrypt), web, API, Keycloak, PostgreSQL and RabbitMQ at `ledger.<domain>` and `auth.<domain>`, with nightly backups. Every push to `main` runs the tests, pushes the images to GitHub Container Registry and deploys over SSH (`.github/workflows/deploy-vps.yml`). Setup and operations: [documentation §19](documentation/README.md#19-deployment-vps), files in `deploy/vps/`.
* **Later: AWS** (eu-west-1): ECS Fargate, RDS PostgreSQL, RabbitMQ on EFS and Keycloak behind one HTTPS load balancer, with Terraform (`infra/terraform`). Its workflow (`.github/workflows/deploy-aws.yml`) only runs by hand. See [documentation §18](documentation/README.md#18-deployment-aws).

## Database migrations

Every module owns its migrations (`src/Modules/<Module>/Ledger.Modules.<Module>.Infrastructure/Migrations`). See [Migrations.md](Migrations.md).

## Known limitations and next steps

* Mirrored debts are applied automatically. Letting the other user cancel or dispute them is future work.
* Totals are not converted between currencies.
* Investments: no fees or dividends, trades are append-only (no edits or backdating), prices are entered by hand.
* A contact can be merged into one user only; unlinking is not supported.
* MediatR 12 and MassTransit 8 are the last Apache-licensed versions. MassTransit 8 receives security fixes until the end of 2026.
