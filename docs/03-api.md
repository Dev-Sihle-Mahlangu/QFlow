# REST API

Swagger UI: `/swagger` (Development). Sign in through the website first; the API uses the same cookie. For `POST`, `PUT` and `DELETE` also send the anti-forgery header `RequestVerificationToken` (the web pages do this automatically). Errors use RFC 7807 problem details: 404 not found, 409 rule violation (slot taken, invalid transition), 401/403 for authentication or permission.

| Method | Route | Who | Purpose |
|---|---|---|---|
| GET | `/api/branches` | public | Active branches with services and hours |
| GET | `/api/branches/{id}` | public | One branch |
| GET | `/api/branches/{id}/services` | public | Services offered |
| GET | `/api/branches/{id}/queue` | staff of branch, admin | Today's queue |
| GET | `/api/appointments/availability?branchId&serviceId&date=yyyy-MM-dd` | signed in | Free slots |
| GET | `/api/appointments/availability/dates?branchId&serviceId` | signed in | Dates with free slots |
| POST | `/api/appointments` | customer | Book (`{branchId, serviceId, date, time}`) |
| GET | `/api/appointments/{id}` | owner | Appointment |
| PUT | `/api/appointments/{id}/reschedule` | owner | Reschedule (`{date, time}`) |
| POST | `/api/appointments/{id}/cancel` | owner | Cancel |
| POST | `/api/appointments/{id}/check-in` | owner, or staff of the branch | Check in |
| GET | `/api/queue/{ticketId}` | owner, or staff of the branch | Live tracker |
| POST | `/api/queue/call-next` | agent | Call next eligible customer |
| POST | `/api/queue/{ticketId}/call` | agent | Call by ticket |
| POST | `/api/queue/{ticketId}/start` | agent, manager | Start service |
| POST | `/api/queue/{ticketId}/complete` | agent, manager | Complete (`{notes}`) |
| POST | `/api/queue/{ticketId}/no-show` | agent, manager | Mark absent |
| GET | `/api/notifications` | signed in | Own notifications |
| GET | `/api/notifications/unread-count` | signed in | Badge count |
| PUT | `/api/notifications/{id}/read` | owner | Mark read |
| GET | `/api/analytics/branch/{id}?from&to&serviceId` | manager of branch, admin | KPIs and chart data |
