# Architecture
Layers: **Controllers** (thin, HTTP only) → **Services** (business rules, interfaces + DI) → **EF Core DbContext** → SQL Server. View models/DTOs separate entities from views. Customers and staff call the *same* `IBookingService`, `IFlightSearchService`, `IRescheduleSearchService`.

Key services: `CityResolver`, `FlightSearchService`, `PricingService`, `BookingService`, `BookingQueryService`, `SkyMilesService`, `ReminderService`, `IPaymentService`/`SimulatedPaymentService`, `CardProtector` (Data Protection), `IAppEmailSender`, `StaffAdminService`, `ScheduleGenerator`, `MaintenanceHostedService`.
Cross-cutting: Identity + cookie auth, policies `StaffOnly`/`AdminOnly`, global anti-forgery, centralized `UseExceptionHandler("/Home/Error")`, server-side validation (DataAnnotations + `IValidatableObject`).
Time: all stored times are UTC; display uses each airport's IANA time zone.

# ER Diagram
```mermaid
erDiagram
  City ||--o{ Airport : has
  Airport ||--o{ Route : origin
  Airport ||--o{ Route : destination
  Airline ||--o{ Aircraft : owns
  Aircraft ||--o{ AircraftSeat : contains
  Route ||--o{ Flight : serves
  Airline ||--o{ Flight : operates
  Aircraft ||--o{ Flight : uses
  Flight ||--o{ FlightFare : prices
  Flight ||--o{ FlightSchedule : "dated as"
  FlightSchedule ||--o{ FlightSeatInventory : "seats per class"
  ApplicationUser ||--o{ Booking : makes
  Booking ||--o{ BookingSegment : contains
  FlightSchedule ||--o{ BookingSegment : "booked on"
  Booking ||--o{ BookingPassenger : carries
  Passenger ||--o{ BookingPassenger : is
  Booking ||--o{ PaymentTransaction : paid_by
  Booking ||--o{ Cancellation : ends_with
  Cancellation ||--o{ RefundTransaction : refunds
  Booking ||--o{ RescheduleHistory : changed_by
  Booking ||--o{ BookingStatusHistory : logs
  ApplicationUser ||--o{ SkyMilesTransaction : earns
  Booking ||--o{ SkyMilesTransaction : relates
```

# Database design
| Schema (logical DB) | Tables |
|---|---|
| `usr` (User DB) | Users, Roles, UserRoles, UserClaims, UserLogins, UserTokens, RoleClaims, SkyMilesTransactions, StaffActionLogs |
| `sched` (Flight Schedule DB) | Cities, Airports, Airlines, Aircraft, AircraftSeats, Routes, Flights, FlightSchedules, FlightFares |
| `resv` (Reservation DB) | FlightSeatInventories, Bookings, BookingSegments, Passengers, BookingPassengers, PaymentTransactions, Cancellations, RefundTransactions, RescheduleHistories, BookingStatusHistories |

Integrity: unique IATA codes, flight numbers, registrations, blocking/confirmation numbers (filtered unique), cancellation numbers, payment/refund references, `SkyMilesTransactions.IdempotencyKey`; unique `(FlightId, DepartureUtc)`, `(FlightScheduleId, TravelClass)`, `(AircraftId, Row, Letter)`; CHECK `Route origin<>destination`, `Arrival>Departure`, and `Blocked+Sold<=Total` (no overbooking); indexes on city name, departure time, booking status/expiry, user/status. One booking row holds all connecting legs and the return trip as `BookingSegments`.
