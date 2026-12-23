# GUI Standards
The existing AeroFlow design is preserved: navy/blue brand palette, Bootstrap 5 grid, existing CSS (`aeroflow.css`, `staff.css`), shared partials (`_Navbar`, `_Footer`, `_FlightCard`, `_Icon`). Rules: every input has a label; validation messages state *what is wrong and how to fix it*; status pills (Confirmed / Blocked / Cancelled) use consistent colours; all times show the airport-local zone label; payments are always labelled "simulated"; an Exit/Back control exists in every multi-step flow; destructive actions ask for confirmation; schedule changes are highlighted in an amber notice.

# Interface Design Document
| Interface | Pages |
|---|---|
| Public | Home (search), Results, Choose city, Flight details lookup, About, Contact, Login, Register |
| Customer (login) | Dashboard, My trips (+ confirm blocked ticket), Booking details, Manage booking (confirm/reschedule/cancel), Reschedule options, Flight status, Profile |
| Booking | Reservation (passenger names, block or purchase, refund rules) |
| Staff (Clerk/Admin) | Dashboard, Schedule, Airports & routes, Aircraft, Pricing, Reservations, Reservation detail, New booking, Cancellations & reschedules, Customers, Payments & refunds, Audit log (Admin) |
Admin-only: add/edit airports, cities, routes, airlines, aircraft, flights, fares, audit log. Clerk and Admin: reservations, bookings for customers, confirm/cancel/reschedule, schedule changes, history.
