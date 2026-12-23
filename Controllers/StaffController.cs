using AeroFlow.Data;
using AeroFlow.Domain;
using AeroFlow.Infrastructure;
using AeroFlow.Models;
using AeroFlow.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace AeroFlow.Controllers
{
    /// <summary>
    /// Clerk/Admin desk. Reservation work goes through the SAME services as the customer site;
    /// master-data maintenance is Admin-only. Every important action is audit-logged.
    /// </summary>
    [Authorize(Policy = Policies.StaffOnly)]
    public class StaffController : Controller
    {
        private readonly ApplicationDbContext _db;
        private readonly UserManager<ApplicationUser> _users;
        private readonly IBookingQueryService _query;
        private readonly IBookingService _bookings;
        private readonly IStaffAdminService _admin;
        private readonly IRescheduleSearchService _reschedule;
        private readonly ICityResolver _cities;
        private readonly IFlightSearchService _search;
        private readonly IAppEmailSender _email;
        private readonly Options.AeroFlowOptions _o;
        private readonly IDashboardService _dash;
        private readonly ITicketPdfService _tickets;

        public StaffController(ApplicationDbContext db, UserManager<ApplicationUser> users, IBookingQueryService query, IBookingService bookings, IStaffAdminService admin,
            IRescheduleSearchService reschedule, ICityResolver cities, IFlightSearchService search, IAppEmailSender email, IOptions<Options.AeroFlowOptions> o, IDashboardService dash, ITicketPdfService tickets)
        { _db = db; _users = users; _query = query; _bookings = bookings; _admin = admin; _reschedule = reschedule; _cities = cities; _search = search; _email = email; _o = o.Value; _dash = dash; _tickets = tickets; }

        private string StaffName => User.Identity?.Name ?? "staff";
        private bool IsAdmin => User.IsInRole(Roles.Admin);
        private IActionResult Back(string action, ServiceResult<string> r)
        { TempData[r.Success ? "StaffMessage" : "StaffError"] = r.Success ? r.Value : r.Error; return RedirectToAction(action); }

        // ---------------------------------------------------------------- dashboard
        public async Task<IActionResult> Index()
        {
            var vm = await _query.StaffDashboardAsync();
            vm.Insights = await _dash.StaffAsync();
            return View(vm);
        }

        // ---------------------------------------------------------------- schedule
        public async Task<IActionResult> Schedule(string? q, DateTime? date)
        {
            var from = (date ?? DateTime.UtcNow.Date).Date; var to = from.AddDays(date.HasValue ? 1 : 7);
            var query = _db.FlightSchedules.AsNoTracking().Where(s => s.DepartureUtc >= from.AddHours(-14) && s.DepartureUtc < to.AddHours(14));
            if (!string.IsNullOrWhiteSpace(q)) { var u = q.Trim().ToUpperInvariant(); query = query.Where(s => s.Flight.FlightNumber.Contains(u)); }
            var rows = await query.OrderBy(s => s.DepartureUtc).Take(200).Select(s => new
            {
                s.Id, s.Flight.FlightNumber, O = s.Flight.Route.OriginAirport.IataCode, D = s.Flight.Route.DestinationAirport.IataCode,
                OTz = s.Flight.Route.OriginAirport.TimeZoneId, DTz = s.Flight.Route.DestinationAirport.TimeZoneId, s.DepartureUtc, s.ArrivalUtc,
                Ac = s.Flight.Aircraft.Model, s.Status, s.OriginalDepartureUtc, s.OriginalArrivalUtc,
                Sold = s.Inventory.Sum(i => i.SoldSeats + i.BlockedSeats), Total = s.Inventory.Sum(i => i.TotalSeats)
            }).ToListAsync();
            var vm = new StaffScheduleVm
            {
                Q = q, Date = date, IsAdmin = IsAdmin,
                Rows = rows.Select(r => new ScheduleRow { Id = r.Id, FlightNumber = r.FlightNumber, Origin = r.O, Destination = r.D,
                    DepLocal = TimeZoneHelper.ToLocal(r.DepartureUtc, r.OTz), ArrLocal = TimeZoneHelper.ToLocal(r.ArrivalUtc, r.DTz), Aircraft = r.Ac, Status = r.Status.ToString(),
                    Sold = r.Sold, Total = r.Total, TimingChanged = r.DepartureUtc != r.OriginalDepartureUtc || r.ArrivalUtc != r.OriginalArrivalUtc }).ToList(),
                Routes = (await _db.Routes.AsNoTracking().Select(r => new SelectItem(r.Id, r.OriginAirport.IataCode + " → " + r.DestinationAirport.IataCode)).ToListAsync()).OrderBy(x => x.Text).ToList(),
                Airlines = await _db.Airlines.AsNoTracking().Select(a => new SelectItem(a.Id, a.IataCode + " - " + a.Name)).ToListAsync(),
                Aircraft = await _db.Aircraft.AsNoTracking().Where(a => a.IsActive).Select(a => new SelectItem(a.Id, a.Registration + " (" + a.Model + ")")).ToListAsync()
            };
            return View(vm);
        }

        [HttpPost]
        public async Task<IActionResult> ChangeSchedule(int id, DateTime departureLocal, DateTime arrivalLocal, FlightScheduleStatus status, bool notify)
        {
            var r = await _admin.ChangeScheduleAsync(id, departureLocal, arrivalLocal, status, StaffName);
            if (!r.Success) { TempData["StaffError"] = r.Error; return RedirectToAction("Schedule"); }
            if (notify) foreach (var e in r.Value!)
                await _email.SendAsync(e, "AeroFlow: your flight schedule has changed", "The timing or status of one of your booked flights changed. Please open Flight Status in your AeroFlow account to see the highlighted new times.");
            TempData["StaffMessage"] = $"Schedule updated. {(notify ? r.Value!.Count + " customer(s) notified." : "No notifications sent.")}";
            return RedirectToAction("Schedule");
        }

        [HttpPost, Authorize(Policy = Policies.AdminOnly)]
        public async Task<IActionResult> AddFlight(string flightNumber, int routeId, int airlineId, int aircraftId, TimeSpan departureTime, int durationMinutes, decimal club, decimal business, decimal first)
            => Back("Schedule", await _admin.AddFlightAsync(flightNumber, routeId, airlineId, aircraftId, departureTime, durationMinutes, club, business, first, StaffName));

        // ---------------------------------------------------------------- airports & routes
        public async Task<IActionResult> Routes()
        {
            var airports = await _db.Airports.AsNoTracking().Include(a => a.City).OrderBy(a => a.IataCode).ToListAsync();
            return View(new StaffRoutesVm
            {
                IsAdmin = IsAdmin,
                Airports = airports.Select(a => new AirportRow { Id = a.Id, Iata = a.IataCode, City = a.City.Qualified, Name = a.Name, Tz = a.TimeZoneId, Active = a.IsActive }).ToList(),
                Cities = (await _db.Cities.AsNoTracking().OrderBy(c => c.Name).ToListAsync()).Select(c => new SelectItem(c.Id, c.Qualified)).ToList(),
                AirportChoices = airports.Select(a => new SelectItem(a.Id, $"{a.IataCode} - {a.City.Name}")).ToList(),
                Routes = await _db.Routes.AsNoTracking().OrderBy(r => r.OriginAirport.IataCode).Select(r => new RouteRow { Route = r.OriginAirport.IataCode + " → " + r.DestinationAirport.IataCode, Km = r.DistanceKm, Active = r.IsActive }).ToListAsync()
            });
        }
        [HttpPost, Authorize(Policy = Policies.AdminOnly)] public async Task<IActionResult> AddCity(string name, string country, string? region, double latitude, double longitude) => Back("Routes", await _admin.AddCityAsync(name, country, region, latitude, longitude, StaffName));
        [HttpPost, Authorize(Policy = Policies.AdminOnly)] public async Task<IActionResult> AddAirport(string iata, string name, int cityId, double latitude, double longitude, string timeZoneId) => Back("Routes", await _admin.AddAirportAsync(iata, name, cityId, latitude, longitude, timeZoneId, StaffName));
        [HttpPost, Authorize(Policy = Policies.AdminOnly)] public async Task<IActionResult> SetAirportActive(int id, bool active) => Back("Routes", await _admin.SetAirportActiveAsync(id, active, StaffName));
        [HttpPost, Authorize(Policy = Policies.AdminOnly)] public async Task<IActionResult> AddRoute(int originId, int destId) => Back("Routes", await _admin.AddRouteAsync(originId, destId, StaffName));

        // ---------------------------------------------------------------- aircraft & seats
        public async Task<IActionResult> Aircraft()
        {
            var ac = await _db.Aircraft.AsNoTracking().Include(a => a.Airline).Include(a => a.Seats).OrderBy(a => a.Registration).ToListAsync();
            var now = DateTime.UtcNow;
            var util = await _db.FlightSchedules.Where(s => s.DepartureUtc >= now).GroupBy(s => s.Flight.AircraftId)
                .Select(g => new { Id = g.Key, Sold = g.Sum(s => s.Inventory.Sum(i => i.SoldSeats + i.BlockedSeats)), Total = g.Sum(s => s.Inventory.Sum(i => i.TotalSeats)) }).ToListAsync();
            return View(new StaffAircraftVm
            {
                IsAdmin = IsAdmin, Airlines = await _db.Airlines.Select(a => new SelectItem(a.Id, a.IataCode + " - " + a.Name)).ToListAsync(),
                Aircraft = ac.Select(a => { var u = util.FirstOrDefault(x => x.Id == a.Id);
                    return new AircraftRow { Id = a.Id, Registration = a.Registration, Model = a.Model, Airline = a.Airline.Name, Active = a.IsActive,
                        First = a.Seats.Count(s => s.TravelClass == TravelClass.First), Business = a.Seats.Count(s => s.TravelClass == TravelClass.Business), Club = a.Seats.Count(s => s.TravelClass == TravelClass.Club),
                        Utilization = u == null || u.Total == 0 ? 0 : (int)(100.0 * u.Sold / u.Total) }; }).ToList()
            });
        }
        [HttpPost, Authorize(Policy = Policies.AdminOnly)] public async Task<IActionResult> AddAirline(string code, string name) => Back("Aircraft", await _admin.AddAirlineAsync(code, name, StaffName));
        [HttpPost, Authorize(Policy = Policies.AdminOnly)] public async Task<IActionResult> AddAircraft(string registration, string model, int airlineId, int first, int business, int club) => Back("Aircraft", await _admin.AddAircraftAsync(registration, model, airlineId, first, business, club, StaffName));
        [HttpPost, Authorize(Policy = Policies.AdminOnly)] public async Task<IActionResult> SetAircraftActive(int id, bool active) => Back("Aircraft", await _admin.SetAircraftActiveAsync(id, active, StaffName));

        // ---------------------------------------------------------------- pricing
        public async Task<IActionResult> Pricing()
        {
            var flights = await _db.Flights.AsNoTracking().OrderBy(f => f.FlightNumber).Select(f => new { f.Id, f.FlightNumber, R = f.Route.OriginAirport.IataCode + " → " + f.Route.DestinationAirport.IataCode, f.Fares }).ToListAsync();
            decimal Fare(IEnumerable<FlightFare> fs, TravelClass c) => fs.FirstOrDefault(x => x.TravelClass == c)?.BaseFare ?? 0;
            var pricing = HttpContext.RequestServices.GetRequiredService<IPricingService>();
            var rules = pricing.RefundRules.Select(r => new RefundRuleRow { Range = $"{r.MinDaysBeforeDeparture}+ days before departure", Percent = r.RefundPercent }).ToList();
            return View(new StaffPricingVm
            {
                IsAdmin = IsAdmin, Rules = rules,
                Tiers = _o.PricingTiers.OrderByDescending(t => t.MinDaysBeforeDeparture).Select(t => $"{t.MinDaysBeforeDeparture}+ days before departure: x{t.Multiplier:0.00} ({t.Label})").ToList(),
                Fares = flights.Select(f => new FareRow { FlightId = f.Id, FlightNumber = f.FlightNumber, Route = f.R, Club = Fare(f.Fares, TravelClass.Club), Business = Fare(f.Fares, TravelClass.Business), First = Fare(f.Fares, TravelClass.First) }).ToList()
            });
        }
        [HttpPost, Authorize(Policy = Policies.AdminOnly)] public async Task<IActionResult> UpdateFare(int flightId, decimal club, decimal business, decimal first) => Back("Pricing", await _admin.UpdateFareAsync(flightId, club, business, first, StaffName));

        // ---------------------------------------------------------------- reservations
        public async Task<IActionResult> Reservations(string? q) => View(new StaffReservationsVm { Q = q, Rows = await _query.StaffSearchAsync(q) });

        public async Task<IActionResult> ReservationDetail(string bookingRef)
        {
            var d = await _query.GetDetailsAsync("", bookingRef, isStaff: true);
            return d == null ? NotFound() : View(d);
        }

        public async Task<IActionResult> DownloadTicket(string bookingRef)
        {
            var r = await _tickets.BuildAsync("", bookingRef, isStaff: true);
            if (!r.Success) { TempData["StaffError"] = r.Error; return RedirectToAction("ReservationDetail", new { bookingRef }); }
            return File(r.Value!.Bytes, "application/pdf", r.Value.FileName);
        }

        [HttpPost]
        public async Task<IActionResult> StaffConfirm(string bookingRef)
        {
            var r = await _bookings.ConfirmBlockAsync("", bookingRef, StaffName);
            await _admin.LogAsync("", StaffName, "ConfirmBlock", $"{bookingRef}: {(r.Success ? "ok" : r.Error)}");
            TempData[r.Success ? "StaffMessage" : "StaffError"] = r.Success ? r.Value!.Message : r.Error;
            return RedirectToAction("ReservationDetail", new { bookingRef = r.Success ? r.Value!.Reference : bookingRef });
        }

        [HttpPost]
        public async Task<IActionResult> StaffCancel(string bookingRef)
        {
            var r = await _bookings.CancelAsync("", bookingRef, isStaff: true, staffName: StaffName);
            await _admin.LogAsync("", StaffName, "CancelBooking", $"{bookingRef}: {(r.Success ? "ok" : r.Error)}");
            TempData[r.Success ? "StaffMessage" : "StaffError"] = r.Success ? r.Value!.Message : r.Error;
            return RedirectToAction("ReservationDetail", new { bookingRef });
        }

        [HttpPost]
        public async Task<IActionResult> StaffReschedule(string bookingRef, DateTime newDate, DateTime? newReturnDate)
        {
            var d = await _query.GetDetailsAsync("", bookingRef, isStaff: true);
            if (d == null) return NotFound();
            if (!d.CanReschedule) { TempData["StaffError"] = d.RescheduleBlockedReason ?? "This ticket cannot be rescheduled."; return RedirectToAction("ReservationDetail", new { bookingRef }); }
            return View("StaffRescheduleOptions", await _reschedule.BuildAsync(d, newDate, newReturnDate));
        }

        [HttpPost]
        public async Task<IActionResult> StaffRescheduleConfirm(string bookingRef, string onward, string? returnKey)
        {
            var r = await _bookings.RescheduleAsync("", bookingRef, onward, returnKey, isStaff: true, staffName: StaffName);
            await _admin.LogAsync("", StaffName, "Reschedule", $"{bookingRef}: {(r.Success ? r.Value!.Reference : r.Error)}");
            TempData[r.Success ? "StaffMessage" : "StaffError"] = r.Success ? r.Value!.Message : r.Error;
            return RedirectToAction("ReservationDetail", new { bookingRef = r.Success ? r.Value!.Reference : bookingRef });
        }

        // ---------------------------------------------------------------- create booking / block for a customer
        [HttpGet]
        public async Task<IActionResult> NewBooking() => View(new StaffNewBookingVm { Search = new FlightSearchViewModel { AirportList = await new CatalogHelper(_db).Airports() } });

        [HttpPost]
        public async Task<IActionResult> NewBookingSearch(StaffNewBookingVm model)
        {
            var s = model.Search;
            s.AirportList = await new CatalogHelper(_db).Airports();
            model.Results = null;
            var cust = await FindCustomerAsync(model.CustomerEmail);
            if (cust == null) { model.Error = "Customer not found. Enter the customer's email address or User ID."; return View("NewBooking", model); }
            if (!ModelState.IsValid) return View("NewBooking", model);

            var o = await _cities.ResolveAsync(s.Origin, null); var d = await _cities.ResolveAsync(s.Destination, null);
            if (o.Status != ResolutionStatus.Resolved || d.Status != ResolutionStatus.Resolved)
            { model.Error = $"Origin/destination problem: {Describe(o, "origin")} {Describe(d, "destination")}"; return View("NewBooking", model); }
            var oa = await _cities.AirportIdsAsync(o.City!.Id); var da = await _cities.AirportIdsAsync(d.City!.Id);
            var cls = Enum.Parse<TravelClass>(s.TravelClass);
            var res = new FlightResultsViewModel { Search = s, OriginLabel = o.City.Qualified, DestinationLabel = d.City.Qualified };
            res.OnwardFlights = await _search.SearchAsync(new SearchRequest(oa, da, s.DepartureDate!.Value, s.DepartureDateTo ?? s.DepartureDate.Value, cls, s.Adults, s.Children, s.Seniors, s.Sort));
            if (s.IsRoundTrip) res.ReturnFlights = await _search.SearchAsync(new SearchRequest(da, oa, s.ReturnDate!.Value, s.ReturnDateTo ?? s.ReturnDate.Value, cls, s.Adults, s.Children, s.Seniors, s.Sort));
            model.Results = res;
            model.Passengers.Clear();
            for (int i = 0; i < s.Adults; i++) model.Passengers.Add(new PassengerInput { Type = "Adult", FirstName = i == 0 ? cust.FirstName : "", LastName = i == 0 ? cust.LastName : "" });
            for (int i = 0; i < s.Children; i++) model.Passengers.Add(new PassengerInput { Type = "Child" });
            for (int i = 0; i < s.Seniors; i++) model.Passengers.Add(new PassengerInput { Type = "Senior" });
            return View("NewBooking", model);
        }

        [HttpPost]
        public async Task<IActionResult> NewBookingCreate(StaffNewBookingVm model, string onward, string? returnKey)
        {
            var cust = await FindCustomerAsync(model.CustomerEmail);
            if (cust == null) { TempData["StaffError"] = "Customer not found."; return RedirectToAction("NewBooking"); }
            var s = model.Search;
            var r = await _bookings.CreateAsync(new CreateBookingRequest
            {
                UserId = cust.Id, OnwardKey = onward ?? "", ReturnKey = returnKey, TravelClass = Enum.Parse<TravelClass>(s.TravelClass), Adults = s.Adults, Children = s.Children, Seniors = s.Seniors,
                Smoking = s.SmokingPreference == "Smoking", Passengers = model.Passengers, Mode = model.Mode == "block" ? BookingMode.Block : BookingMode.Purchase, StaffName = StaffName
            });
            await _admin.LogAsync("", StaffName, "CreateBooking", $"{cust.Email} {model.Mode}: {(r.Success ? r.Value!.Reference : r.Error)}");
            if (!r.Success) { TempData["StaffError"] = r.Error; return RedirectToAction("NewBooking"); }
            TempData["StaffMessage"] = r.Value!.Message;
            return RedirectToAction("ReservationDetail", new { bookingRef = r.Value.Reference });
        }

        private static string Describe(CityResolution r, string side) => r.Status switch
        {
            ResolutionStatus.Ambiguous => $"The {side} \"{r.Query}\" is ambiguous: {string.Join(" | ", r.Candidates.Select(c => c.Qualified))}. Type the airport code (e.g. LHR).",
            ResolutionStatus.Unserviced => $"{r.Query} is not serviced; nearest serviced city is {r.Nearest?.Qualified} ({r.Nearest?.DistanceKm} km).",
            ResolutionStatus.NotFound => $"The {side} \"{r.Query}\" was not found.", _ => ""
        };

        private async Task<ApplicationUser?> FindCustomerAsync(string? emailOrId) =>
            string.IsNullOrWhiteSpace(emailOrId) ? null : await _users.FindByEmailAsync(emailOrId.Trim()) ?? await _users.FindByNameAsync(emailOrId.Trim());

        // tiny helper so the staff controller does not need the public catalog service
        private sealed class CatalogHelper
        {
            private readonly ApplicationDbContext _db; public CatalogHelper(ApplicationDbContext db) => _db = db;
            public Task<List<AirportOption>> Airports() => _db.Airports.AsNoTracking().Where(a => a.IsActive).OrderBy(a => a.City.Name)
                .Select(a => new AirportOption { Iata = a.IataCode, City = a.City.Name, Name = a.Name }).ToListAsync();
        }

        // ---------------------------------------------------------------- history, customers, payments, audit
        public async Task<IActionResult> Cancellations()
        {
            var vm = new StaffHistoryVm
            {
                Cancellations = await _db.Cancellations.AsNoTracking().OrderByDescending(c => c.CreatedUtc).Take(100).Select(c => new CancellationRow
                { Number = c.CancellationNumber, BookingRef = c.Booking.ConfirmationNumber ?? c.Booking.BlockingNumber ?? "", Type = c.WasConfirmed ? "Confirmed" : "Blocked", Percent = c.RefundPercent, Refund = c.RefundAmount, Miles = c.MilesDeducted, By = c.CancelledBy ?? "", DateUtc = c.CreatedUtc }).ToListAsync(),
                Reschedules = await _db.RescheduleHistories.AsNoTracking().OrderByDescending(c => c.CreatedUtc).Take(100).Select(c => new RescheduleRow
                { OldNumber = c.OldConfirmationNumber ?? "", NewNumber = c.NewConfirmationNumber ?? "", Difference = c.FareDifference, By = c.PerformedBy ?? "", DateUtc = c.CreatedUtc, Old = c.OldItinerary, New = c.NewItinerary }).ToListAsync()
            };
            return View(vm);
        }

        public async Task<IActionResult> Customers(string? q)
        {
            var query = _users.Users.AsNoTracking();
            if (!string.IsNullOrWhiteSpace(q)) { var t = q.Trim(); query = query.Where(u => u.Email!.Contains(t) || u.UserName!.Contains(t) || u.FirstName.Contains(t) || u.LastName.Contains(t) || u.PhoneNumber!.Contains(t)); }
            var list = await query.OrderBy(u => u.LastName).Take(100).ToListAsync();
            var counts = await _db.Bookings.GroupBy(b => b.UserId).Select(g => new { g.Key, N = g.Count() }).ToListAsync();
            return View(new StaffCustomersVm { Q = q, Rows = list.Select(u => new CustomerRow { Id = u.Id, Name = u.FullName, Email = u.Email ?? "", UserName = u.UserName ?? "", Miles = u.SkyMiles, CardLast4 = u.CardLast4, Bookings = counts.FirstOrDefault(c => c.Key == u.Id)?.N ?? 0 }).ToList() });
        }

        public async Task<IActionResult> Payments()
        {
            var pay = await _db.PaymentTransactions.AsNoTracking().OrderByDescending(p => p.CreatedUtc).Take(100).Select(p => new StaffPaymentRow
            { DateUtc = p.CreatedUtc, Type = p.Kind.ToString(), Status = p.Status.ToString(), Amount = p.Amount, Reference = p.Reference, BookingRef = p.Booking != null ? (p.Booking.ConfirmationNumber ?? p.Booking.BlockingNumber ?? "") : "(no booking)" }).ToListAsync();
            var refunds = await _db.RefundTransactions.AsNoTracking().OrderByDescending(p => p.CreatedUtc).Take(100).Select(p => new StaffPaymentRow
            { DateUtc = p.CreatedUtc, Type = p.Kind + " refund", Status = p.Status.ToString(), Amount = p.Amount, Reference = p.Reference, BookingRef = p.Booking.ConfirmationNumber ?? p.Booking.BlockingNumber ?? "", IsRefund = true }).ToListAsync();
            return View(new StaffHistoryVm { Payments = pay.Concat(refunds).OrderByDescending(x => x.DateUtc).ToList() });
        }

        [Authorize(Policy = Policies.AdminOnly)]
        public async Task<IActionResult> AuditLog() => View(await _db.StaffActionLogs.AsNoTracking().OrderByDescending(l => l.CreatedUtc).Take(200)
            .Select(l => new AuditRow { DateUtc = l.CreatedUtc, Staff = l.StaffName, Action = l.Action, Details = l.Details }).ToListAsync());
    }
}
