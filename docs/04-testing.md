# Testing

Run everything: `dotnet test`, or Visual Studio **Test -> Run All Tests**.

## Unit tests (`BusinessLogic/`)
Pure rules with no database: status transitions (including all terminal states), queue ordering (early, late, tie-breaks), waiting-time maths (the 12 x 6 / 3 = 24 example, no counters, remaining time, history threshold), arrival recommendation, slot generation and overlap, check-in window, branch access.

## Integration tests (`IntegrationTests/`)
Run the real services against a temporary **SQLite file database** with a fixed fake clock (`TestKit.cs`). A file (not in-memory) allows several DbContexts at once, which the concurrency tests need.

Covered: booking, past/out-of-hours/advance-limit rejection, overbooking, daily capacity, slot listing, overlapping bookings by one customer, **simultaneous bookings for the last slot**, unique ticket numbers under concurrency, notification de-duplication, cancel (cut-off, ownership, slot freed), reschedule (same reference, full slot, new day), check-in (window, duplicates, kiosk, ownership, branch), calling order, full call-start-complete flow with timestamps, out-of-order transitions, double calls, **two agents racing for one customer**, cross-branch access, no-show grace, estimates after cancellation and with no counters.

## Provider note
Production uses SQL Server; tests use SQLite for speed. Row-version concurrency tokens are SQL Server only and are skipped on SQLite; correctness relies on the in-process lock plus atomic conditional updates, which behave the same on both.
