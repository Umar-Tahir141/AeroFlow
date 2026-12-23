# Customer Requirement Specification (from the assignment PDF)
| ID | Requirement | PDF § | Implemented in |
|---|---|---|---|
| R1 | Registered users / new-user registration / guest access | 7 | AccountController, `[Authorize]` on Booking & Customer |
| R2 | Registration fields incl. preferred card; Sky Miles = 0 | 8 | RegisterViewModel, ApplicationUser |
| R3 | Profile update any time | 17 | CustomerController.Profile |
| R4 | City text entry, ambiguity, nearest serviced city + distance | 9 | CityResolver, ResolveCities view |
| R5 | Direct and connecting routes, transfer points, multi-leg itinerary | 9 | FlightSearchService (DFS) |
| R6 | Class, trip type, date or range, adults/children/seniors, smoking | 10 | FlightSearchViewModel + validation |
| R7 | Flight no., local departure/arrival, duration with time zones, seats | 11 | FlightOption, _FlightCard |
| R8 | Separate onward/return selection | 11 | Results view (radio per table) |
| R9 | Total party price, flexible pricing, cancellation rules table | 12 | PricingService, appsettings |
| R10 | Block only if departure > 14 days; free; blocking number; seats held | 13 | BookingService.CreateAsync |
| R11 | Purchase: charge card, confirmation no., seats, Sky Miles | 13 | BookingService, SimulatedPaymentService, SkyMilesService |
| R12 | Email reminder 3 weeks before departure | 13/14 | ReminderService, MaintenanceHostedService |
| R13 | Confirm blocked ticket via blocking number | 14 | BookingService.ConfirmBlockAsync |
| R14 | Reschedule confirmed only; seat swap; price difference; new confirmation no. | 15 | BookingService.RescheduleAsync |
| R15 | Cancel blocked/confirmed; refund %; cancellation no.; miles deducted | 16 | BookingService.CancelAsync |
| R16 | Ticket status by number; timing changes highlighted | 18 | BookingDetails view |
| R17 | Flight details by number + date, no login | 19 | HomeController.FlightDetails |
| R18 | Three databases | 20 | Schemas usr / sched / resv |
| R19 | Clerk/Admin GUI with same operations | 21 | StaffController |
| R20 | Comments, documentation, report | 23/24 | Source comments, /Docs |

Values the PDF leaves undefined (prices, refund %, pricing formula) are chosen by the developer and configurable; see Algorithms.
