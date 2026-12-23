# Algorithms
## 1. City resolution (PDF §9)
1. Parse input: `(IATA)` or 3-letter code → airport; else exact city name; else prefix; else airport-name contains. Optional ", qualifier" narrows duplicates.
2. 0 matches → not found. >1 distinct cities → show all with region/country and let the user choose. 1 city → if it has an active airport on an active route it is *serviced*.
3. Not serviced → nearest serviced city by haversine distance; show city and km.

## 2. Route search (direct + connecting)
1. Convert the requested local date(s) to a UTC window at the origin time zone.
2. One SQL query loads every non-cancelled leg departing in the window (+4 days for later legs) with seats ≥ party size in the class and a published fare.
3. Depth-first search from each leg that starts at an origin airport: append a next leg when its origin = previous destination, departure ≥ previous arrival + 90 min (and ≤ 24 h), the airport was not already visited, and legs ≤ 3 (max 2 stops). Stop when a destination airport is reached.
4. Journey duration = last arrival UTC − first departure UTC (correct across time zones). Journeys over 36 h are dropped.
5. Sort by total price or duration; return the best 60.

## 3. Flexible pricing
`leg price = base fare × (adults + children×0.75 + seniors×0.90) × tier multiplier`, tier chosen by days until departure (≥45: 0.85, ≥30: 1.00, ≥14: 1.15, ≥7: 1.30, else 1.50). Price is locked into the booking when sold/blocked.

## 4. Blocking
Allowed only if departure − now > 14 days. Seats are incremented in `BlockedSeats` with a guarded atomic UPDATE (`Total − Blocked − Sold ≥ n`). Expiry = departure − 14 days. Reminder due at departure − 21 days; if already past at creation, sent immediately. A guarded `UPDATE … WHERE ReminderStatus = Pending` makes reminders send once.

## 5. Purchase / confirm
Transaction: hold or convert seats → create/update booking → simulated charge → on success confirmation number + payment row + Sky Miles → commit. On failure → rollback (seats released), failed attempt recorded.

## 6. Sky Miles
`miles = Σ segment distance km × passengers`. Ledger rows have a unique idempotency key (`EARN:{id}`, `REVERSE:{id}`, `ADJ:{id}:{n}`), so duplicates are impossible.

## 7. Cancellation
Blocked: release held seats, free. Confirmed: refund % from the first rule whose minimum days ≤ days to departure; simulated refund; release sold seats; reverse earned miles; cancellation number. A failed refund rolls everything back.

## 8. Rescheduling
Confirmed only. Search alternatives with the normal engine; in one transaction release old seats, hold new seats, charge (difference>0) or credit (<0) via the simulated service, retire old segments (kept), add new segments, issue new confirmation number, write `RescheduleHistory`, adjust miles.

## 9. Automatic expiry
Background service every 5 min: blocks past `BlockExpiresUtc` → status Expired, seats released, history written.
