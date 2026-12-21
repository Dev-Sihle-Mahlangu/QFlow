# Manual test checklist (complete customer journey)

Use the demo accounts from the README. Tick each item.

## Customer
- [ ] Register a new account; weak passwords are rejected with clear messages
- [ ] Sign out and in; wrong password shows a friendly error; 5 wrong attempts lock the account briefly
- [ ] Book: organisation -> branch -> service -> date -> time -> review -> confirm
- [ ] Confirmation shows a ticket (e.g. A015) and booking reference (QF-XXXXXXXX)
- [ ] Notification bell shows an unread badge and a "booked" message
- [ ] A just-booked slot no longer shows as available for others
- [ ] Reschedule keeps the booking reference; cancel frees the slot
- [ ] Cannot cancel inside the cut-off window; cannot open another customer's appointment (404)
- [ ] Check-in is refused outside the window, accepted inside it; second check-in refused
- [ ] Tracker shows ahead / now serving / wait / service time / arrival advice and updates with no refresh
- [ ] Turn the network off and on: the dot turns red then green and data re-syncs

## Agent
- [ ] Dashboard shows my counter and today's stats
- [ ] Call next picks the earliest eligible checked-in customer; absent customers are never called
- [ ] Start, then complete with notes; counter returns to Available
- [ ] Customer absent: refused during grace period for non-arrived customers, allowed after
- [ ] Going offline returns a called customer to the queue
- [ ] Cannot open another branch's data

## Manager
- [ ] Live queue and KPIs update automatically
- [ ] Change a service duration or daily limit; availability changes
- [ ] Add/edit a counter; set hours; add a temporary closure (affected customers are notified)
- [ ] Analytics filters work; CSV opens in Excel

## Admin
- [ ] Create organisation, branch, service, staff user; change role; deactivate user (signed out within a minute)
- [ ] Activity log shows these actions

## Public
- [ ] `/Display/Board/1` shows ticket + counter only (no names), updates live
- [ ] `/Display/Kiosk/1` checks in by reference or ticket number
