# Architecture

## Projects

| Project | Purpose | Depends on |
|---|---|---|
| `QFlow.Core` | Entities, enums, DTOs, service interfaces and **pure business rules** (`QueueStatusRules`, `QueueOrdering`, `WaitingTimeCalculator`, `ArrivalRecommendation`, `SlotCalculator`, `CheckInWindow`, `Access`). No EF Core or ASP.NET. | none |
| `QFlow.Infrastructure` | `ApplicationDbContext`, migrations, service implementations, seed data. | Core |
| `QFlow.Web` | MVC and API controllers, Razor views, SignalR hubs, background worker, composition root (`Program.cs`). | Core, Infrastructure |
| `QFlow.Tests` | xUnit unit and integration tests. | all |

Controllers are thin: they validate, call a service, and map the result to a view or status code. All rules live in services or in `Core/Rules`.

## Services

| Service | Responsibility |
|---|---|
| `AppointmentService` | Availability, booking, cancel, reschedule, history |
| `TicketNumberService` | Next ticket number per branch, day and prefix |
| `CheckInService` | Check-in eligibility and the three check-in methods |
| `QueueService` | Call next / by number, start, complete, no-show |
| `QueueQueryService` | Ordered queue, branch queue, public display snapshot, agent stats |
| `WaitingTimeService` | Live tracker: position, wait, service time, arrival advice, delay |
| `NotificationService` | De-duplicated notifications and position alerts |
| `QueueEvents` / `SignalRPublisher` | After any queue change: alerts plus live pushes |
| `BranchService` | Branch services, counters, hours, rules, closures, employees |
| `AdminService` | Organisations, branches, services, users, roles, settings, logs |
| `AnalyticsService` | KPIs, charts, CSV export |
| `MaintenanceService` | Once a minute: "approaching" notices and delay refresh |

## Queue ordering

Only tickets in status **Waiting** (checked in) are eligible; booked-but-absent customers never block the queue.

1. Effective time = the later of the scheduled time and the check-in time. Early arrivals wait for their slot; late arrivals do not jump ahead of on-time customers.
2. Ties: earlier check-in first, then ticket id.

An agent's next customer is the first in this order whose service the agent's counter supports.

## Concurrency

- **Booking:** an in-process lock per branch and day plus a `Serializable` transaction. Availability is re-checked inside the lock, so two requests for the last slot cannot both succeed. A unique index on (branch, date, ticket number) and on booking reference is the final safety net.
- **Calling:** every state change is an atomic `UPDATE ... WHERE status = <expected>` (`ExecuteUpdate`). Only one agent can move a ticket from Waiting to Called, and a counter is claimed with `WHERE status = Available`, so a counter cannot take two customers.
- **Check-in:** the same conditional update prevents duplicate check-ins.
- **Counters offline/closed:** a Called (not started) customer returns to Waiting; a customer in service must be finished first.

## Real-time

`QueueHub` (authenticated): every connection joins `user-{id}` and, for agents and managers, `branch-{id}-staff`. Clients cannot choose groups, so customers only ever receive their own tracker and notifications. `DisplayHub` (anonymous) sends only a privacy-safe snapshot (ticket numbers and counter numbers). After a reconnect the browser re-fetches full state, so missed messages never matter; the database is the source of truth.

## Time

All appointment dates and times are branch-local (South Africa, UTC+2, no daylight saving). Operational timestamps (check-in, called, service start/end) are UTC. `IClock` abstracts "now" so tests are deterministic.

## Security

Identity password hashing, lockout, role-based authorisation, server-side ownership and branch checks (API returns 404 rather than 403 for other people's tickets), anti-forgery on all unsafe requests (including the API), parameterised EF queries, HttpOnly cookies, CSV formula-injection neutralisation, and no personal data on public screens.
