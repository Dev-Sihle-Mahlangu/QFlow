# QFlow

**Know your place. Own your time.**

QFlow is a smart appointment and virtual queue management system built with ASP.NET Core MVC, Entity Framework Core, SQL Server and SignalR. It combines online booking with a live virtual queue, so customers can see their position, estimated wait and recommended arrival time, while branches get real operational data.

> QFlow is a fictional demonstration project. It is not affiliated with any government department or company. All organisations, branches and people in the demo data are fictional.

## Business problem

An appointment guarantees a time slot, not a service time. Customers still queue physically, cannot see their position and cannot tell when to arrive. Branches lack visibility into workloads, delays, no-shows and counter utilisation.

## Solution

Every confirmed appointment receives a queue ticket (A001, B014...). The system distinguishes between customers who have **booked** and customers who are **physically present** (checked in). Estimates are calculated from real queue data, never from ticket-number arithmetic, and update live over SignalR.

## Features

- **Booking:** organisation, branch, service, date and slot wizard; availability from operating hours, closures, counters, durations, existing bookings and daily limits; no double booking or overbooking (even under simultaneous requests); cancel and reschedule with a cut-off rule.
- **Virtual queue:** unique tickets per branch, day and service prefix; documented ordering algorithm; check-in by account, kiosk or agent; call next / call by number / start / complete / no-show; counters with supported services.
- **Live tracking (SignalR):** customers see customers ahead, now serving, estimated wait, estimated service time, branch delay and a recommended arrival time, without refreshing.
- **Waiting-time intelligence:** `(workload ahead + remaining active time) / available counters`, using 30-day history when there are at least 10 samples.
- **Notifications:** persistent, de-duplicated, real-time, with an unread badge.
- **Analytics:** KPIs, seven Chart.js charts, date/branch/service filters, CSV export, all from the database.
- **Public queue display and check-in kiosk** that never show personal data.
- **Role-based access:** Customer, Service Agent, Branch Manager, System Administrator, with server-side ownership and branch checks.
- **REST API** with Swagger.

## Technology

C#, ASP.NET Core MVC and Web API (.NET 10), Entity Framework Core 10 (Code First), ASP.NET Core Identity, SQL Server (LocalDB or Express), SignalR, Bootstrap 5, Bootstrap Icons, Chart.js, xUnit, SQLite (tests only), Swagger.

## Solution structure

```
QFlow.sln
src/QFlow.Core            entities, enums, DTOs, interfaces, pure business rules (no EF, no ASP.NET)
src/QFlow.Infrastructure  DbContext, migrations, service implementations, seed data
src/QFlow.Web             MVC controllers, API controllers, SignalR hubs, views, wwwroot
tests/QFlow.Tests         unit tests (rules) and integration tests (services on SQLite)
docs/                     planning, architecture, database, API, testing, manual test checklist
```

Dependencies flow `Web -> Infrastructure -> Core`. See [docs/02-architecture.md](docs/02-architecture.md).

## Getting started

### 1. Install

- **Visual Studio 2026 (or 2022 17.14+ with the .NET 10 SDK installed)** with the *ASP.NET and web development* and *Data storage and processing* workloads (this installs SQL Server LocalDB).
- **.NET 10 SDK** (included with Visual Studio 2026 or installable separately; check with `dotnet --list-sdks`).
- Optional: **SQL Server Management Studio (SSMS)** to inspect the database.
- Optional: Git.

### 2. Open and restore

Open `QFlow.sln` in Visual Studio and let NuGet restore the packages (or run `dotnet restore`). Set **QFlow.Web** as the startup project.

### 3. Create the database

The connection string in `src/QFlow.Web/appsettings.json` targets LocalDB (`(localdb)\MSSQLLocalDB`, database `QFlowDb`). To use SQL Server Express instead, change the server to `.\SQLEXPRESS`; do not put real passwords in this file (use User Secrets, see below).

Generate the initial migration once (the repository does not ship one because it must be created with your installed tooling):

**Visual Studio:** *Tools -> NuGet Package Manager -> Package Manager Console*, set *Default project* to `QFlow.Infrastructure`, then:

```powershell
Add-Migration InitialCreate -Project QFlow.Infrastructure -StartupProject QFlow.Web
```

**Command line:**

```bash
dotnet tool update --global dotnet-ef --version 10.0.*
dotnet ef migrations add InitialCreate --project src/QFlow.Infrastructure --startup-project src/QFlow.Web
```

You do not need to run `Update-Database`: on startup the app applies migrations, creates the roles and (in Development) seeds the demo data. If you ever want to do it manually: `Update-Database -Project QFlow.Infrastructure -StartupProject QFlow.Web`.

> Do not run the app before creating the migration. Without a migration the app falls back to `EnsureCreated`, which later conflicts with migrations. If that happened, drop the database (`Drop-Database` / `dotnet ef database drop`) and start again.

### 4. Run

Press **F5** (profile `QFlow.Web`, https://localhost:7180). The first start seeds fictional data; this takes a few seconds because every demo account is created through Identity.

### 5. Inspect in SSMS

Connect to server `(localdb)\MSSQLLocalDB` with Windows Authentication, then open **Databases -> QFlowDb -> Tables**. Useful queries:

```sql
SELECT * FROM QueueTickets WHERE QueueDate = CAST(GETDATE() AS date);
SELECT * FROM Appointments ORDER BY AppointmentDate DESC;
```

### Secrets

Real credentials never belong in Git. For a non-LocalDB server use User Secrets:

```bash
dotnet user-secrets set "ConnectionStrings:DefaultConnection" "Server=...;Database=QFlowDb;User Id=...;Password=...;TrustServerCertificate=True" --project src/QFlow.Web
```

## Local demonstration accounts

Demo data is created **only in the Development environment**. All demo accounts share the password `Demo@12345`. Never use this password anywhere else.

| Role | Email |
|---|---|
| System administrator | admin@qflow.example |
| Branch manager (Johannesburg) | manager.jhb@qflow.example |
| Branch manager (Pretoria) | manager.pta@qflow.example |
| Branch manager (Durban) | manager.dbn@qflow.example |
| Branch manager (Sandton) | manager.sdt@qflow.example |
| Service agents | agent.jhb1@qflow.example ... agent.jhb3, agent.pta1-2, agent.dbn1-3, agent.sdt1-2 |
| Customers | customer01@qflow.example ... customer22@qflow.example |

Demo data covers four branches (Johannesburg, Pretoria, Durban, Sandton), two organisations, six services, 10 counters, 22 customers, 30 days of history (completed, cancelled and no-show), plus today's queue (in service, being called, waiting, upcoming) and future bookings. Dates are relative to the current date.

### A good demo walkthrough

1. Sign in as `customer01@qflow.example` and open the dashboard; if they have an appointment today the live tracker is shown.
2. In another browser, sign in as `agent.jhb1@qflow.example`, use **Call next customer**, **Start service** and **Complete service**; watch the customer's tracker update without refreshing.
3. Open `/Display/Board/1` on a second screen for the public queue display.
4. Sign in as `manager.jhb@qflow.example` for live queue, analytics, counters and hours.
5. Sign in as the administrator for organisations, branches, users and the activity log.

## Testing

```bash
dotnet test
```

In Visual Studio: **Test -> Run All Tests** (Test Explorer). Unit tests cover the pure rules (status transitions, ordering, waiting time, arrival advice, slots, check-in window, access). Integration tests run the real services against a temporary SQLite database with a fake clock and cover booking validation, overbooking, simultaneous bookings, ticket generation, cancel and reschedule, check-in, calling, completion, no-shows, ownership and concurrent calls. See [docs/04-testing.md](docs/04-testing.md) and the manual checklist in [docs/05-manual-test-checklist.md](docs/05-manual-test-checklist.md).

## API

Swagger UI is available in Development at `/swagger`. The API uses the same sign-in cookie as the website, and state-changing requests require the anti-forgery header. See [docs/03-api.md](docs/03-api.md).

## Documentation

| Document | Contents |
|---|---|
| [docs/01-planning.md](docs/01-planning.md) | Requirements, roles, algorithms, roadmap |
| [docs/02-architecture.md](docs/02-architecture.md) | Projects, services, concurrency, real-time design |
| [docs/03-api.md](docs/03-api.md) | REST endpoints |
| [docs/04-testing.md](docs/04-testing.md) | Test strategy and how to run |
| [docs/05-manual-test-checklist.md](docs/05-manual-test-checklist.md) | End-to-end checks |
| [docs/06-troubleshooting.md](docs/06-troubleshooting.md) | Common problems |

## Screenshots

Add screenshots to the `screenshots/` folder and reference them here after running the app (landing page, booking, live tracker, agent dashboard, manager analytics, public display).

## Git

```bash
git init                      # start a repository
git add .                     # stage everything (.gitignore keeps build output and secrets out)
git commit -m "feat: initial QFlow application"   # save a snapshot
git branch -M main            # name the main branch
git remote add origin https://github.com/<you>/qflow.git
git push -u origin main       # publish
```

## Future improvements

GPS and traffic-aware departure recommendations (consent-based), predictive analytics, email/SMS/WhatsApp/push notifications, QR check-in, email verification, and cloud deployment. The architecture keeps these additive: notifications go through `INotificationService`, real-time through `IRealtimePublisher`, and time through `IClock`.

## Roadmap

Delivered in this version: planning, environment, database, authentication, management modules, booking, queue engine, real-time, waiting-time intelligence, analytics, UI, tests and documentation. Not started: deployment (only after local testing is complete).

## Known limitations

- Single-instance design: the booking lock is in-process and backed by a serializable database transaction; scaling out would rely on the transaction alone.
- Email confirmation is off (accounts are active immediately) to keep the demo self-contained.
- Times are branch-local South African time (UTC+2, no daylight saving); timestamps are stored in UTC.
