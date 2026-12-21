# QFlow

Booking an appointment should mean knowing when you'll receive service. However, in many organisations, having an appointment does not mean avoiding the queue.

Customers still arrive at branches without knowing how busy they are, how many people are ahead of them, how long they will wait, or when they should actually arrive. They spend unnecessary time waiting, while branches struggle to manage customer flow, monitor delays, track no-shows and understand counter utilisation.

**QFlow solves this problem by connecting appointment bookings with a live virtual queue management system.**

Instead of leaving customers guessing, QFlow gives them visibility into their queue position, estimated waiting time, current service activity and recommended arrival time. At the same time, branches gain the tools and operational insights needed to manage appointments, queues and service delivery more effectively.

## How the Solution Works

Every confirmed appointment receives a unique queue ticket (A001, B014...). The system distinguishes between customers who have **booked** and customers who are **physically present** (checked in).

Waiting-time estimates are calculated using actual queue data rather than ticket-number arithmetic. As queue activity changes, customer information updates in real time through SignalR.

> QFlow is a fictional demonstration project. It is not affiliated with any government department or company. All organisations, branches and people in the demo data are fictional.

## Features

- **Appointment booking:** Organisation, branch, service, date and slot wizard; availability calculated from operating hours, closures, counters, durations, existing bookings and daily limits. Prevents double booking and overbooking, including simultaneous requests. Supports cancellation and rescheduling with a cut-off rule.
- **Virtual queue management:** Unique tickets per branch, day and service prefix; documented ordering algorithm; check-in by account, kiosk or agent; call next, call by number, start, complete and no-show operations; counters with supported services.
- **Live tracking (SignalR):** Customers see customers ahead, now serving, estimated wait, estimated service time, branch delay and recommended arrival time without refreshing.
- **Waiting-time intelligence:** Calculates waiting estimates using `(workload ahead + remaining active time) / available counters`, using 30-day history when there are at least 10 samples.
- **Notifications:** Persistent, de-duplicated, real-time notifications with an unread badge.
- **Analytics:** KPIs, seven Chart.js charts, date/branch/service filters and CSV export, with data retrieved from the database.
- **Public queue display and check-in kiosk:** Allows queue visibility and customer check-in without exposing personal information.
- **Role-based access:** Customer, Service Agent, Branch Manager and System Administrator, with server-side ownership and branch checks.
- **REST API:** API endpoints documented through Swagger.

## Technology Stack

| Category | Technologies |
|---|---|
| Language | C# |
| Framework | ASP.NET Core MVC and Web API (.NET 10) |
| ORM | Entity Framework Core 10 (Code First) |
| Authentication | ASP.NET Core Identity |
| Database | SQL Server (LocalDB or Express) |
| Real-time communication | SignalR |
| Frontend | Bootstrap 5, Bootstrap Icons |
| Data visualisation | Chart.js |
| Testing | xUnit, SQLite (tests only) |
| API documentation | Swagger |

## Solution Structure

```text
QFlow.sln
src/QFlow.Core
    entities, enums, DTOs, interfaces,
    pure business rules (no EF, no ASP.NET)

src/QFlow.Infrastructure
    DbContext, migrations, service implementations,
    seed data

src/QFlow.Web
    MVC controllers, API controllers, SignalR hubs,
    views, wwwroot

tests/QFlow.Tests
    unit tests (rules) and integration tests
    (services on SQLite)

docs/
    planning, architecture, database, API,
    testing, manual test checklist
```

Dependencies flow:

`Web -> Infrastructure -> Core`

See [docs/02-architecture.md](docs/02-architecture.md).

## Getting Started

### 1. Install the Requirements

- **Visual Studio 2026** (or Visual Studio 2022 17.14+ with the .NET 10 SDK installed), including the *ASP.NET and web development* and *Data storage and processing* workloads. The latter installs SQL Server LocalDB.
- **.NET 10 SDK**, included with Visual Studio 2026 or installable separately. Verify using `dotnet --list-sdks`.
- Optional: **SQL Server Management Studio (SSMS)** to inspect the database.
- Optional: Git.

### 2. Open and Restore the Project

Open `QFlow.sln` in Visual Studio and allow NuGet to restore the packages.

Alternatively, run:

```bash
dotnet restore
```

Set **QFlow.Web** as the startup project.

### 3. Create the Database

The connection string in `src/QFlow.Web/appsettings.json` targets SQL Server LocalDB:

```text
(localdb)\MSSQLLocalDB
```

The database name is `QFlowDb`.

To use SQL Server Express instead, change the server to:

```text
.\SQLEXPRESS
```

Do not store real passwords in this file. Use User Secrets for sensitive credentials.

**Generate the initial migration once.**

The repository does not ship an initial migration because it must be created using your installed tooling.

**Using Visual Studio:**

1. Open *Tools -> NuGet Package Manager -> Package Manager Console*.
2. Set the Default Project to `QFlow.Infrastructure`.
3. Run:

```powershell
Add-Migration InitialCreate -Project QFlow.Infrastructure -StartupProject QFlow.Web
```

**Using the command line:**

```bash
dotnet tool update --global dotnet-ef --version 10.0.*

dotnet ef migrations add InitialCreate --project src/QFlow.Infrastructure --startup-project src/QFlow.Web
```

You do not need to run `Update-Database`. On startup, the application applies migrations, creates the roles and, in the Development environment, seeds the demo data.

If you prefer to update the database manually:

```powershell
Update-Database -Project QFlow.Infrastructure -StartupProject QFlow.Web
```

> **Important:** Do not run the application before creating the migration. Without a migration, the application falls back to `EnsureCreated`, which later conflicts with migrations. If this happens, drop the database using `Drop-Database` or `dotnet ef database drop` and start again.

### 4. Run the Application

Press **F5** in Visual Studio.

Startup profile:

```text
QFlow.Web
https://localhost:7180
```

The first startup seeds fictional demonstration data. This takes a few seconds because every demo account is created through ASP.NET Core Identity.

### 5. Inspect the Database Using SSMS

Connect to:

```text
(localdb)\MSSQLLocalDB
```

Use Windows Authentication.

Navigate to:

```text
Databases -> QFlowDb -> Tables
```

Useful SQL queries:

```sql
SELECT *
FROM QueueTickets
WHERE QueueDate = CAST(GETDATE() AS date);

SELECT *
FROM Appointments
ORDER BY AppointmentDate DESC;
```

### Secrets and Connection Strings

Real credentials should never be committed to Git.

For a non-LocalDB SQL Server instance, use User Secrets:

```bash
dotnet user-secrets set "ConnectionStrings:DefaultConnection" "Server=...;Database=QFlowDb;User Id=...;Password=...;TrustServerCertificate=True" --project src/QFlow.Web
```

## Local Demonstration Accounts

Demo data is created **only in the Development environment**.

All demonstration accounts share the following password:

```text
Demo@12345
```

Never use this password anywhere else.

| Role | Email |
|---|---|
| System Administrator | admin@qflow.example |
| Branch Manager (Johannesburg) | manager.jhb@qflow.example |
| Branch Manager (Pretoria) | manager.pta@qflow.example |
| Branch Manager (Durban) | manager.dbn@qflow.example |
| Branch Manager (Sandton) | manager.sdt@qflow.example |
| Service Agents | agent.jhb1@qflow.example ... agent.jhb3, agent.pta1-2, agent.dbn1-3, agent.sdt1-2 |
| Customers | customer01@qflow.example ... customer22@qflow.example |

### Demonstration Data

The application includes:

- Four branches: Johannesburg, Pretoria, Durban and Sandton.
- Two organisations.
- Six services.
- Ten counters.
- Twenty-two customers.
- Thirty days of historical data, including completed, cancelled and no-show appointments.
- Today's queue, including customers in service, being called, waiting and upcoming.
- Future bookings.

Dates are relative to the current date.

### Recommended Demonstration Walkthrough

The following walkthrough demonstrates how the different roles interact with the system.

1. **Customer experience:** Sign in using `customer01@qflow.example` and open the dashboard. If the customer has an appointment today, the live tracker is displayed.

2. **Service agent experience:** In another browser, sign in using `agent.jhb1@qflow.example`. Use **Call next customer**, **Start service** and **Complete service**. Observe how the customer's tracker updates without refreshing the page.

3. **Public queue display:** Open `/Display/Board/1` on a second screen to view the public queue display.

4. **Branch manager experience:** Sign in using `manager.jhb@qflow.example` to access the live queue, analytics, counters and operating hours.

5. **System administrator experience:** Sign in as the administrator to manage organisations, branches, users and the activity log.

## Testing

Run the automated test suite using:

```bash
dotnet test
```

Alternatively, in Visual Studio:

**Test -> Run All Tests**

### Unit Tests

Unit tests cover the application's pure business rules, including:

- Status transitions.
- Queue ordering.
- Waiting-time calculations.
- Arrival recommendations.
- Booking slots.
- Check-in windows.
- Access rules.

### Integration Tests

Integration tests run the real services against a temporary SQLite database with a fake clock.

They cover:

- Booking validation.
- Overbooking prevention.
- Simultaneous bookings.
- Ticket generation.
- Cancellation and rescheduling.
- Customer check-in.
- Calling customers.
- Service completion.
- No-shows.
- Ownership validation.
- Concurrent calls.

Additional testing information is available in:

- [docs/04-testing.md](docs/04-testing.md)
- [docs/05-manual-test-checklist.md](docs/05-manual-test-checklist.md)

## API

Swagger UI is available in the Development environment at:

```text
/swagger
```

The API uses the same sign-in cookie as the website.

State-changing requests require the anti-forgery header.

For endpoint documentation and further API information, see [docs/03-api.md](docs/03-api.md).

## Project Documentation

The project includes additional documentation covering planning, architecture, API design, testing and troubleshooting.

| Document | Contents |
|---|---|
| [docs/01-planning.md](docs/01-planning.md) | Requirements, roles, algorithms and roadmap |
| [docs/02-architecture.md](docs/02-architecture.md) | Projects, services, concurrency and real-time design |
| [docs/03-api.md](docs/03-api.md) | REST endpoints |
| [docs/04-testing.md](docs/04-testing.md) | Test strategy and how to run tests |
| [docs/05-manual-test-checklist.md](docs/05-manual-test-checklist.md) | End-to-end checks |
| [docs/06-troubleshooting.md](docs/06-troubleshooting.md) | Common problems and troubleshooting |

## Screenshots

Screenshots can be added to the `screenshots/` folder after running the application.

Recommended screenshots include:

- Landing page.
- Appointment booking process.
- Customer live queue tracker.
- Service agent dashboard.
- Branch manager analytics.
- Public queue display.

These screenshots will help demonstrate the application's functionality and user interface.

## Git Setup

To initialise and publish the repository:

```bash
git init

git add .

git commit -m "feat: initial QFlow application"

git branch -M main

git remote add origin https://github.com/<you>/qflow.git

git push -u origin main
```

The `.gitignore` file keeps build output and secrets out of the repository.

## Future Improvements

Potential improvements include:

- GPS and traffic-aware departure recommendations (consent-based).
- Predictive analytics.
- Email, SMS, WhatsApp and push notifications.
- QR code check-in.
- Email verification.
- Cloud deployment.

The existing architecture keeps these improvements additive:

- Notifications go through `INotificationService`.
- Real-time communication goes through `IRealtimePublisher`.
- Time management goes through `IClock`.

## Development Roadmap

### Delivered in This Version

- Project planning.
- Development environment setup.
- Database implementation.
- Authentication.
- Management modules.
- Appointment booking.
- Queue engine.
- Real-time updates.
- Waiting-time intelligence.
- Analytics.
- User interface.
- Automated testing.
- Project documentation.

### Not Started

- Deployment, which will only take place after local testing is complete.

## Known Limitations

- **Single-instance design:** The booking lock is in-process and backed by a serializable database transaction. Scaling out would rely on the transaction alone.
- **Email confirmation:** Email confirmation is disabled. Accounts are activated immediately to keep the demonstration self-contained.
- **Time zones:** Times are branch-local South African time (UTC+2, no daylight saving). Timestamps are stored in UTC.

---
## Copyright

Copyright © 2026. All rights reserved.

This repository is published for portfolio and demonstration purposes only. Viewing the source code does not grant permission to copy, modify, distribute, reproduce or use any part of this project without prior written permission from the copyright owner.

**QFlow | Know your place. Own your time.**
