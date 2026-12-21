# QFlow – Phase 1: Planning & Requirements

**QFlow – Smart Appointment & Virtual Queue Management System**
*Know your place. Own your time.*

> QFlow is a fictional demonstration product. It is not affiliated with any government department or company. All data is fictional.

---

## 1. Problem and solution

**Problem.** An appointment guarantees a time slot, not a service time. Customers still queue physically, can't see their position, and can't tell when to arrive. Branches lack visibility into workload, delays, no-shows and counter utilisation.

**Solution.** QFlow combines online booking with a **virtual queue**. Every booking gets a ticket. Customers check in on arrival, track position and estimated wait live, and receive notifications. Agents serve customers from counters. Managers get analytics from real data.

**Core differentiator:** the distinction between *booked* and *physically present*, and live estimates computed from real queue data (never hardcoded, never "ticket number minus ticket number").

## 2. Scope

### In scope (version 1, local only)
Booking, rescheduling, cancellation, ticketing, check-in, queue engine, SignalR live updates, in-app notifications, waiting-time and arrival recommendation, counters, analytics + CSV export, public queue display, role-based admin, seed data, automated tests, Swagger, GitHub documentation.

### Out of scope (later phases)
GPS/travel-time, ML forecasting, email/SMS/WhatsApp/push, QR check-in, cloud deployment. The architecture leaves seams for them (e.g. `INotificationChannel`, location stays out of the core entities).

## 3. Roles and permission matrix

| Capability | Customer | Agent | Manager | Admin |
|---|:-:|:-:|:-:|:-:|
| Register / profile | ✔ | ✔ | ✔ | ✔ |
| Book / cancel / reschedule own appointment | ✔ | – | – | – |
| Track own ticket, notifications | ✔ | – | – | – |
| Check customers in (on behalf) | – | ✔ | ✔ | – |
| Call / start / complete / no-show (own branch) | – | ✔ | ✔ | – |
| View branch queue and appointments | – | own branch | own branch | all |
| Manage counters, branch services, hours, booking limits | – | – | own branch | all |
| Branch analytics and CSV reports | – | own stats | own branch | all |
| Manage organisations, branches, services, users, roles, settings | – | – | – | ✔ |
| View activity logs | – | – | branch | all |

**Ownership rules (enforced server-side on every request):**
- Customer: `appointment.CustomerId == currentUserId`.
- Agent/Manager: `resource.BranchId == user.BranchId`.
- Admin: unrestricted, but actions are logged.
- UI hiding is never the only protection; every controller/API action checks the policy.

## 4. Functional requirements (summary)

| ID | Module | Key requirements |
|---|---|---|
| FR-1 | Identity | Register, login, logout, profile, roles, activate/deactivate accounts |
| FR-2 | Catalogue | Organisations → branches → services; per-branch duration/capacity |
| FR-3 | Availability | Slots from operating hours, closures, counters, duration, existing bookings, daily capacity; no past or out-of-hours slots |
| FR-4 | Booking | 7-step wizard, booking reference, ticket on confirmation, cancel/reschedule with cut-off rules |
| FR-5 | Queue | Per-branch/day/service-prefix tickets, status machine, ordering algorithm, no double calls |
| FR-6 | Check-in | Account, kiosk (reference/ticket), agent; configurable window; no duplicates |
| FR-7 | Counters | Status, supported services, agent assignment, call/start/complete timestamps |
| FR-8 | Real-time | SignalR hubs, authorised groups, reconnect handling |
| FR-9 | Estimation | Waiting-time service, estimated service time, delay, arrival recommendation |
| FR-10 | Notifications | Persistent + real-time, de-duplicated, unread badge |
| FR-11 | Analytics | KPIs, 7 charts, filters, CSV export, all from DB |
| FR-12 | Public display | Privacy-safe TV screen per branch |
| FR-13 | Admin | Orgs, branches, services, users, roles, settings, activity log |
| FR-14 | API | REST + DTOs + Swagger + ownership checks |

## 5. Non-functional requirements

- **Security:** Identity hashing, policy-based authorisation, anti-forgery on forms, parameterised EF queries, secure cookies, User Secrets for config, no secrets in Git.
- **Privacy (POPIA principles):** data minimisation, no ID numbers, no personal data on public displays, access limited by role/branch. No legal-compliance claims.
- **Reliability:** transactions + concurrency tokens for booking/calling; friendly errors; structured logging of unexpected exceptions.
- **Performance:** indexed queue/availability queries; SignalR sends only to relevant groups.
- **Maintainability:** thin controllers, service layer, interfaces only where they add testability.
- **Usability:** mobile-first customer UI, desktop-first agent/manager UI, WCAG-minded contrast and labels.
- **Testability:** time abstraction (`IClock`) so tests never depend on the real clock.

## 6. Architecture

### 6.1 Solution structure

```
QFlow.sln
├── QFlow.Core            (no dependencies on other projects)
│   ├── Entities/         plain domain classes
│   ├── Enums/            AppointmentStatus, QueueStatus, CounterStatus, NotificationType
│   ├── Interfaces/       IAppointmentService, IQueueService, IWaitingTimeService, IClock ...
│   ├── DTOs/             request/response objects used by API and services
│   └── Rules/            pure business rules (status transitions, slot math)
├── QFlow.Infrastructure  (references Core)
│   ├── Data/             ApplicationDbContext, EF configurations, Migrations
│   ├── Services/         service implementations (use DbContext)
│   └── SeedData/         demo data + roles
├── QFlow.Web             (references Core + Infrastructure)
│   ├── Controllers/      MVC controllers (thin)
│   ├── Controllers/Api/  REST API controllers
│   ├── Views/, ViewModels/, Hubs/, Middleware/, wwwroot/
│   └── Program.cs, appsettings.json
└── QFlow.Tests           (references all)
    ├── Services/  BusinessLogic/  IntegrationTests/
```

**Dependency rule:** `Web → Infrastructure → Core`. Core knows nothing about EF, ASP.NET or SignalR. This keeps business rules testable and easy to explain in interviews.

> Pragmatic note: services live in Infrastructure and use `ApplicationDbContext` directly. We do **not** add a generic repository on top of EF Core; `DbContext` is already a unit of work, and the extra layer would be overengineering.

### 6.2 Services

| Service | Responsibility |
|---|---|
| `AppointmentService` | Availability, book, cancel, reschedule, history |
| `TicketNumberService` | Atomically issue next ticket per branch + date + prefix |
| `QueueService` | Ordering, call next/specific, start, complete, no-show, transitions |
| `CheckInService` | Eligibility + window validation, three check-in methods |
| `WaitingTimeService` | Estimated wait, service time, delay, arrival recommendation |
| `NotificationService` | Create de-duplicated notifications, push via hub |
| `BranchService` | Branches, hours, settings, counters, branch services |
| `AnalyticsService` | KPI and chart queries, CSV data |
| `ActivityLogService` | Audit entries |

### 6.3 Request flow

```
Browser ──► MVC Controller / API Controller (auth + validation)
                │
                ▼
          Service (business rules, transaction)
                │
        ┌───────┴────────┐
        ▼                ▼
   EF Core → SQL Server   IHubContext<QueueHub> → SignalR groups → browsers
```

### 6.4 SignalR design

| Hub | Groups | Who joins |
|---|---|---|
| `QueueHub` | `user-{userId}` | Authenticated customer (own notifications + own ticket) |
| `QueueHub` | `branch-{branchId}-staff` | Agents/managers of that branch only |
| `DisplayHub` | `display-{branchId}` | Public display (anonymous, receives only ticket number + counter) |

- Server validates group joins against the logged-in user; clients cannot join arbitrary groups.
- On reconnect the client calls the API to **re-fetch full state**, then continues with pushed updates (handles missed messages and page refresh).
- Hub pushes are *triggers/snapshots*; the database remains the source of truth.

## 7. Database design (reviewed and improved)

### 7.1 Improvements over the proposed schema

| Issue in proposal | Improvement |
|---|---|
| Ticket numbers `A001` need safe uniqueness | Add `TicketSequence` (BranchId, QueueDate, Prefix, LastNumber, RowVersion) and a unique index on QueueTicket (BranchId, QueueDate, TicketNumber) |
| No prefix per service | Add `Service.TicketPrefix` (e.g. A, B, C) |
| Overbooking protection undefined | Slot capacity computed in a serializable transaction; plus `RowVersion` and unique index on `BookingReference` |
| Queue queries need branch/service | Denormalise `BranchId`, `ServiceId` onto `QueueTicket` (read-heavy, indexed) |
| Check-in window, buffer, no-show grace are configurable | New `BranchSettings` table (1:1 with Branch) |
| Temporary closures | New `BranchClosure` (BranchId, From, To, Reason) |
| Appointment duration/end | Add `DurationMinutes` snapshot to `Appointment` so later config changes don't alter old bookings |
| Duplicate notifications | `Notification.DedupKey` + unique filtered index (UserId, DedupKey) |
| System-wide settings | New `SystemSetting` (Key, Value) |
| Audit detail | `ActivityLog.Details`, `IpAddress` |
| Stats need service notes/no-show time | `QueueTicket.NoShowTime`, `ServiceNotes` |
| `BranchOperatingHours` duplicates `Branch.OpeningTime/ClosingTime` | Keep `BranchOperatingHours` as the source of truth; drop open/close from `Branch` |
| Concurrency | `RowVersion` (`byte[]`, `[Timestamp]`) on Appointment, QueueTicket, ServiceCounter, TicketSequence |
| Delete safety | `DeleteBehavior.Restrict` for most relations; use `IsActive` soft-deactivation instead of deleting |

### 7.2 Tables

**AspNetUsers (ApplicationUser)** – Id, FirstName(50), LastName(50), Email, PhoneNumber, BranchId? (FK), IsActive, CreatedAt. *Identity tables (roles, claims…) are generated by Identity.*

**Organisation** – OrganisationId, OrganisationName(150, unique), Description(500), IsActive, CreatedAt

**Branch** – BranchId, OrganisationId (FK), BranchName(150), Address(250), City(100), Province(100), IsActive. Unique (OrganisationId, BranchName)

**BranchOperatingHours** – OperatingHoursId, BranchId (FK), DayOfWeek, OpeningTime (`TimeOnly`), ClosingTime, IsClosed. Unique (BranchId, DayOfWeek)

**BranchSettings** – BranchId (PK/FK), ArrivalBufferMinutes, CheckInOpensMinutesBefore, CheckInClosesMinutesAfter, NoShowGraceMinutes, CancelCutoffMinutes, MaxAdvanceBookingDays, SlotIntervalMinutes

**BranchClosure** – BranchClosureId, BranchId, StartDateTime, EndDateTime, Reason(250)

**Service** – ServiceId, ServiceName(100, unique), Description(500), TicketPrefix(char 1), DefaultDurationMinutes, IsActive

**BranchService** – BranchServiceId, BranchId, ServiceId, DurationMinutes, DailyCapacity, IsActive. Unique (BranchId, ServiceId)

**ServiceCounter** – CounterId, BranchId, CounterNumber, AssignedAgentId? (FK users), Status, RowVersion. Unique (BranchId, CounterNumber)

**CounterService** – CounterServiceId, CounterId, ServiceId. Unique (CounterId, ServiceId)

**Appointment** – AppointmentId, CustomerId, BranchId, ServiceId, BookingReference(12, unique), AppointmentDate (`DateOnly`), AppointmentTime (`TimeOnly`), DurationMinutes, Status, CreatedAt, UpdatedAt, RowVersion. Index (BranchId, AppointmentDate, ServiceId, Status), (CustomerId, AppointmentDate)

**TicketSequence** – TicketSequenceId, BranchId, QueueDate, Prefix, LastNumber, RowVersion. Unique (BranchId, QueueDate, Prefix)

**QueueTicket** – QueueTicketId, AppointmentId (unique, 1:1), BranchId, ServiceId, TicketNumber(10), QueueDate, QueueStatus, CheckInTime?, CalledTime?, ServiceStartTime?, ServiceEndTime?, NoShowTime?, CounterId?, ServiceNotes(500), RowVersion. Unique (BranchId, QueueDate, TicketNumber). Index (BranchId, QueueDate, QueueStatus)

**Notification** – NotificationId, UserId, Message(300), NotificationType, IsRead, CreatedAt, RelatedAppointmentId?, DedupKey(100)

**ActivityLog** – ActivityLogId, UserId?, Action(100), EntityType(100), EntityId(50), Details(500), IpAddress(45), CreatedAt

**SystemSetting** – Key(100, PK), Value(500)

### 7.3 Relationships (ERD)

```mermaid
erDiagram
    Organisation ||--o{ Branch : has
    Branch ||--o{ BranchOperatingHours : has
    Branch ||--|| BranchSettings : configured_by
    Branch ||--o{ BranchClosure : has
    Branch ||--o{ BranchService : offers
    Service ||--o{ BranchService : offered_at
    Branch ||--o{ ServiceCounter : has
    ServiceCounter ||--o{ CounterService : supports
    Service ||--o{ CounterService : supported_by
    ApplicationUser ||--o{ ServiceCounter : assigned_to
    Branch ||--o{ ApplicationUser : employs
    ApplicationUser ||--o{ Appointment : books
    Branch ||--o{ Appointment : receives
    Service ||--o{ Appointment : for
    Appointment ||--o| QueueTicket : has
    ServiceCounter ||--o{ QueueTicket : serves
    Branch ||--o{ TicketSequence : issues
    ApplicationUser ||--o{ Notification : receives
    ApplicationUser ||--o{ ActivityLog : performs
```

Key points: Customers and staff are both `ApplicationUser` distinguished by role. `Branch.BranchId` on a user is set only for staff. A ticket exists only once an appointment is confirmed.

## 8. Status model

### 8.1 Appointment status

`Booked → Confirmed → CheckedIn → Completed`
Side exits: `Cancelled` (from Booked/Confirmed/CheckedIn before being called), `NoShow` (from Confirmed/CheckedIn after grace period).

Simplification used in the build: booking auto-moves `Booked → Confirmed` once the ticket is issued in the same transaction, so `Booked` is a short-lived state and `Confirmed` is the normal "scheduled" state.

### 8.2 Queue ticket status

| From | Allowed to |
|---|---|
| Booked/Confirmed (not present) | CheckedIn, Cancelled, NoShow |
| CheckedIn | Waiting, Cancelled, NoShow |
| Waiting | Called, Cancelled, NoShow |
| Called | InService, Waiting (customer not at counter yet / recall), NoShow |
| InService | Completed |
| Completed / Cancelled / NoShow | terminal – no transitions |

`CheckedIn → Waiting` happens immediately for eligible tickets; `CheckedIn` is retained as the audit-visible moment of arrival. All transitions live in one pure class `QueueStatusRules.CanTransition(from, to)`, unit-tested exhaustively.

### 8.3 Counter status
`Available ⇄ Busy`, `Available/Busy ⇄ Offline` (temporary), `Closed` (end of day/manager action). A counter can only be Busy while it holds a Called/InService ticket.

## 9. Core algorithms

### 9.1 Slot availability

For branch B, service S, date D:
1. Reject if D is in the past, beyond `MaxAdvanceBookingDays`, branch inactive, day marked `IsClosed`, or within a `BranchClosure`.
2. Generate candidate start times from opening to `closing − duration` at `SlotIntervalMinutes`.
3. Drop past times for today (now + minimum lead time).
4. **Slot capacity** = number of counters that support S and are not Closed, minus appointments overlapping this slot (any service sharing those counters is accounted for by counting overlapping appointments against total eligible counters).
5. Drop slots with capacity ≤ 0 and any day where `BranchService.DailyCapacity` is reached.

Booking repeats steps 1–5 inside a **Serializable transaction** (or `UPDLOCK`/`HOLDLOCK` on the count query) before inserting, so two simultaneous requests for the last slot cannot both succeed. The loser receives a friendly "that slot was just taken" message.

### 9.2 Ticket issuing
Inside the booking transaction: increment `TicketSequence.LastNumber` for (Branch, Date, Prefix) using `RowVersion` and retry on `DbUpdateConcurrencyException` → format `{Prefix}{Number:D3}` (A001). The unique index is the final safety net.

### 9.3 Queue ordering (documented rule)

Only tickets with status **Waiting** are *eligible*. Booked-but-absent customers never block the queue.

Ordering key for eligible tickets, ascending:
1. **Scheduled time (effective)** = `max(AppointmentDateTime, CheckInTime)` – an early arrival waits for their slot time; a late arrival is treated as arriving at check-in and does not jump ahead of on-time customers.
2. **Grace tie-break:** on-time check-ins before late check-ins at the same effective time.
3. **CheckInTime**, then **QueueTicketId** (deterministic).

An agent's *next eligible customer* is the first ticket in this order whose service the agent's counter supports. Branch manager may override with "call by ticket number" (still logged). Customers early by more than the check-in window cannot check in at all.

**Calling safely:** within a transaction, select the ticket `WHERE Status = Waiting` and update to `Called` with the counter; `RowVersion` conflict means another agent got it → retry with the next ticket. A repeated call on an already-Called ticket returns a friendly error.

### 9.4 Waiting-time estimate

For a waiting ticket T in branch B:

```
ahead      = eligible tickets ordered before T that share a counter pool with T's service
workload   = Σ duration(ahead tickets)  +  Σ remaining time of active InService/Called tickets
duration(t)= historical average (last 30 days, same branch+service, if ≥ 10 samples)
             else BranchService.DurationMinutes
capacity   = number of counters Available or Busy that support T's service
wait       = workload / capacity            (capacity = 0 → "No counters currently available")
est.service time = now + wait
remaining(active) = max(0, expectedDuration − (now − ServiceStartTime))
delay      = max(0, now − scheduledStart of the oldest unserved Waiting ticket)
```

Rounded up to the next minute and shown as "about N minutes". Recalculation triggers: check-in, cancel, no-show, call, start, complete, counter open/close, duration setting change. Results are computed on demand and pushed via SignalR; they are not stored as authoritative values.

Example: 12 ahead × 6 min ÷ 3 counters = 24 min.

### 9.5 Arrival recommendation
`Recommended arrival = EstimatedServiceTime − ArrivalBufferMinutes` (default 15). If that is already past → "Please head to the branch now". Not shown if already checked in. No travel-time claims in v1.

## 10. Key user workflows

**Customer booking:** Register/Login → pick organisation → branch → service → date → slot → review → confirm → booking reference + ticket + in-app notification.

**Day of visit:** Notification "approaching" → arrival recommendation → arrive → check in (account / kiosk / agent) → live tracker (position, ahead, wait, est. time) → ticket called notification (counter number) → service → completed notification.

**Agent:** Login → select/confirm counter → queue view → Call next → customer arrives → Start → Complete (notes) / No-show → repeat. Counter offline → its current ticket returns to Waiting at the front.

**Manager:** Dashboard → configure services/counters/hours/limits → monitor live queue → reports, CSV export.

**Admin:** Manage organisations/branches/services/users/roles → settings → system analytics → activity log.

**Edge cases handled (from your list):** last-slot race, out-of-hours/past booking, cancel/reschedule (reschedule = atomic cancel-old + book-new, keeps the same reference), early/late arrival, no-show grace, counter offline, long/short services, branch closure (affected appointments flagged and customers notified), no counters, double call, cross-user/branch access (403/404 without leaking existence), page refresh, SignalR reconnect, failed transactions (rolled back, friendly message, logged).

## 11. REST API surface

As listed in your prompt, grouped as `/api/branches`, `/api/appointments`, `/api/queue`, `/api/notifications`, `/api/analytics`. All use DTOs, return 200/201/204/400/401/403/404/409 appropriately (409 = slot taken / invalid status transition), and are documented in Swagger. MVC views call the same services directly, not the API, except for live widgets that use `fetch`.

## 12. Seed data plan

- Roles; 1 admin; 2 organisations (e.g. *Metro Civic Services*, *Harbour Bank*, both fictional).
- 3+ branches: Johannesburg, Pretoria, Durban; hours Mon–Fri 08:00–16:00, Sat 08:00–12:00, Sun closed.
- Services with prefixes: Smart ID (A), Passport (B), Document Collection (C), Account Opening (D), Customer Support (E), Licence Renewal (F).
- 2 managers, 4+ agents, 4–6 counters, 20+ customers.
- Appointments relative to today: history (completed/cancelled/no-show) for the last 30 days for analytics, plus today's mixed statuses and future bookings.
- Demo passwords only in Development, documented in README, never used elsewhere.

## 13. Testing strategy

- **Unit (xUnit, in-memory fakes + fixed `IClock`):** status rules, slot math, ordering, waiting time, arrival recommendation, validation.
- **Integration (SQLite in-memory or SQL Server LocalDB test DB):** booking capacity, concurrent bookings (`Task.WhenAll`), concurrent ticket calls, ticket sequence uniqueness, authorization/ownership.
- **Manual checklist:** written in Phase 12.

## 14. Roadmap

| Phase | Deliverable | Git commit message (example) |
|---|---|---|
| 1 | This document | `docs: add phase 1 planning and requirements` |
| 2 | Solution, projects, packages, LocalDB, Git | `chore: initialise solution structure` |
| 3 | Entities, DbContext, migrations, seed, verify in SSMS | `feat(db): add domain model and initial migration` |
| 4 | Identity, roles, role dashboards | `feat(auth): identity and role-based access` |
| 5 | Org/branch/service/counter/hours management | `feat(admin): core management modules` |
| 6 | Availability and booking, cancel, reschedule, history | `feat(booking): appointment workflow` |
| 7 | Queue engine and concurrency | `feat(queue): virtual queue engine` |
| 8 | SignalR, notifications, public display | `feat(realtime): live updates` |
| 9 | Waiting time, arrival recommendation, tests | `feat(estimation): waiting time service` |
| 10 | Analytics and CSV | `feat(analytics): dashboards and reports` |
| 11 | UI/UX polish | `style: branding and responsive layouts` |
| 12 | Testing and fixes | `test: unit and integration suites` |
| 13 | Portfolio preparation | `docs: readme, screenshots, architecture` |
| 14 | Future enhancements (only after your approval) | – |

## 15. Decisions to confirm before Phase 2

1. **.NET version:** use the newest LTS your Visual Studio supports. We'll check with `dotnet --list-sdks` in Phase 2 (.NET 8 LTS works with VS 2022; newer LTS versions may require a newer Visual Studio).
2. **Database engine:** SQL Server LocalDB (installs with Visual Studio) or SQL Server Express. Both work with SSMS.
3. **Time zone:** store appointment date/time as local branch time (South Africa, `SAST`, no daylight saving) and timestamps (`CreatedAt`, etc.) in UTC.
4. **Slot interval:** default 15 minutes, configurable per branch.
