using AeroFlow.Data;
using AeroFlow.Domain;
using AeroFlow.Infrastructure;
using AeroFlow.Models;
using AeroFlow.Options;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace AeroFlow.Services
{
    public interface IBookingQueryService
    {
        Task<List<TripViewModel>> GetTripsAsync(string userId, CancellationToken ct = default);
        Task<TripViewModel?> FindTripAsync(string userId, string reference, bool isStaff = false, CancellationToken ct = default);
        Task<BookingDetailsViewModel?> GetDetailsAsync(string userId, string reference, bool isStaff = false, CancellationToken ct = default);
        Task<List<TripViewModel>> StaffSearchAsync(string? query, CancellationToken ct = default);
        Task<StaffDashboardViewModel> StaffDashboardAsync(CancellationToken ct = default);
        Task<List<string>> AffectedEmailsAsync(int scheduleId, CancellationToken ct = default);
    }

    /// <summary>Read side: turns entities into the view models used by customer and staff pages.</summary>
    public class BookingQueryService : IBookingQueryService
    {
        private readonly ApplicationDbContext _db;
        private readonly IPricingService _pricing;
        private readonly AeroFlowOptions _o;
        public BookingQueryService(ApplicationDbContext db, IPricingService pricing, IOptions<AeroFlowOptions> o) { _db = db; _pricing = pricing; _o = o.Value; }

        private IQueryable<Booking> Full() => _db.Bookings.AsNoTracking().AsSplitQuery()
            .Include(b => b.User)
            .Include(b => b.Segments).ThenInclude(s => s.FlightSchedule).ThenInclude(f => f.Flight).ThenInclude(f => f.Aircraft)
            .Include(b => b.Segments).ThenInclude(s => s.FlightSchedule).ThenInclude(f => f.Flight).ThenInclude(f => f.Airline)
            .Include(b => b.Segments).ThenInclude(s => s.FlightSchedule).ThenInclude(f => f.Flight).ThenInclude(f => f.Route).ThenInclude(r => r.OriginAirport).ThenInclude(a => a.City)
            .Include(b => b.Segments).ThenInclude(s => s.FlightSchedule).ThenInclude(f => f.Flight).ThenInclude(f => f.Route).ThenInclude(r => r.DestinationAirport).ThenInclude(a => a.City);

        // ---- mapping -----------------------------------------------------
        private static FlightSegment ToSegment(BookingSegment s)
        {
            var f = s.FlightSchedule.Flight; var r = f.Route;
            return new FlightSegment
            {
                ScheduleId = s.FlightScheduleId, FlightNumber = f.FlightNumber, FromIata = r.OriginAirport.IataCode, ToIata = r.DestinationAirport.IataCode,
                FromCity = r.OriginAirport.City.Name, ToCity = r.DestinationAirport.City.Name,
                DepartureUtc = s.FlightSchedule.DepartureUtc, ArrivalUtc = s.FlightSchedule.ArrivalUtc,
                Departure = TimeZoneHelper.ToLocal(s.FlightSchedule.DepartureUtc, r.OriginAirport.TimeZoneId),
                Arrival = TimeZoneHelper.ToLocal(s.FlightSchedule.ArrivalUtc, r.DestinationAirport.TimeZoneId),
                DepartureZone = TimeZoneHelper.OffsetLabel(s.FlightSchedule.DepartureUtc, r.OriginAirport.TimeZoneId),
                ArrivalZone = TimeZoneHelper.OffsetLabel(s.FlightSchedule.ArrivalUtc, r.DestinationAirport.TimeZoneId),
                Aircraft = f.Aircraft.Model, Airline = f.Airline.Name, Status = s.FlightSchedule.Status.ToString(), DistanceKm = s.DistanceKm
            };
        }

        private static TripViewModel ToTrip(Booking b)
        {
            var segs = b.Segments.Where(s => s.IsActive).OrderBy(s => s.Sequence).ToList();
            if (segs.Count == 0) segs = b.Segments.OrderBy(s => s.Sequence).ToList();
            var onward = segs.Where(s => s.Direction == SegmentDirection.Onward).ToList();
            var first = segs.First();
            var fr = first.FlightSchedule.Flight.Route;
            string route = b.TripType == TripType.RoundTrip
                ? $"{onward.First().FlightSchedule.Flight.Route.OriginAirport.IataCode} ⇄ {onward.Last().FlightSchedule.Flight.Route.DestinationAirport.IataCode}"
                : string.Join(" → ", new[] { onward.First().FlightSchedule.Flight.Route.OriginAirport.IataCode }
                    .Concat(onward.Select(s => s.FlightSchedule.Flight.Route.DestinationAirport.IataCode)));
            var trip = new TripViewModel
            {
                BookingRef = b.Status == BookingStatus.Blocked ? b.BlockingNumber! : (b.ConfirmationNumber ?? b.BlockingNumber ?? ""),
                FlightNumber = string.Join(" + ", segs.Select(s => s.FlightSchedule.Flight.FlightNumber)),
                Route = route, Status = b.Status.ToString(), TravelClass = b.TravelClass.ToString(), Amount = b.TotalAmount,
                TravelDate = TimeZoneHelper.ToLocal(first.FlightSchedule.DepartureUtc, fr.OriginAirport.TimeZoneId),
                CustomerName = b.User?.FullName ?? ""
            };
            // Highlight last-minute timing changes (PDF section 18).
            var changed = segs.FirstOrDefault(s => s.FlightSchedule.DepartureUtc != s.BookedDepartureUtc || s.FlightSchedule.ArrivalUtc != s.BookedArrivalUtc);
            if (changed != null)
            {
                var r = changed.FlightSchedule.Flight.Route;
                trip.ScheduleChanged = true; trip.ChangedFlightNumber = changed.FlightSchedule.Flight.FlightNumber;
                trip.PreviousDeparture = TimeZoneHelper.ToLocal(changed.BookedDepartureUtc, r.OriginAirport.TimeZoneId);
                trip.PreviousArrival = TimeZoneHelper.ToLocal(changed.BookedArrivalUtc, r.DestinationAirport.TimeZoneId);
                trip.NewDeparture = TimeZoneHelper.ToLocal(changed.FlightSchedule.DepartureUtc, r.OriginAirport.TimeZoneId);
                trip.NewArrival = TimeZoneHelper.ToLocal(changed.FlightSchedule.ArrivalUtc, r.DestinationAirport.TimeZoneId);
            }
            return trip;
        }

        public async Task<List<TripViewModel>> GetTripsAsync(string userId, CancellationToken ct = default)
        {
            var list = await Full().Where(b => b.UserId == userId).OrderByDescending(b => b.CreatedUtc).ToListAsync(ct);
            return list.Where(b => b.Segments.Count > 0).Select(ToTrip).ToList();
        }

        public async Task<TripViewModel?> FindTripAsync(string userId, string reference, bool isStaff = false, CancellationToken ct = default)
        {
            var r = reference.Trim().ToUpperInvariant();
            var q = Full().Where(b => b.BlockingNumber == r || b.ConfirmationNumber == r);
            if (!isStaff) q = q.Where(b => b.UserId == userId);
            var b = await q.FirstOrDefaultAsync(ct);
            return b == null ? null : ToTrip(b);
        }

        public async Task<BookingDetailsViewModel?> GetDetailsAsync(string userId, string reference, bool isStaff = false, CancellationToken ct = default)
        {
            var r = reference.Trim().ToUpperInvariant();
            var q = Full().Include(b => b.BookingPassengers).ThenInclude(p => p.Passenger)
                .Include(b => b.Payments).Include(b => b.Cancellations).Include(b => b.StatusHistory)
                .Where(b => b.BlockingNumber == r || b.ConfirmationNumber == r);
            if (!isStaff) q = q.Where(b => b.UserId == userId);
            var b = await q.FirstOrDefaultAsync(ct);
            if (b == null) return null;

            var refunds = await _db.RefundTransactions.AsNoTracking().Where(x => x.BookingId == b.Id).ToListAsync(ct);
            var segs = b.Segments.Where(s => s.IsActive).OrderBy(s => s.Sequence).ToList();
            if (segs.Count == 0) segs = b.Segments.OrderBy(s => s.Sequence).ToList();
            var trip = ToTrip(b);
            var tz = segs.First().FlightSchedule.Flight.Route.OriginAirport.TimeZoneId;
            double days = (b.FirstDepartureUtc - DateTime.UtcNow).TotalDays;
            bool future = b.FirstDepartureUtc > DateTime.UtcNow;
            int pct = b.Status == BookingStatus.Confirmed ? _pricing.RefundPercent(days) : 0;

            var vm = new BookingDetailsViewModel
            {
                Trip = trip, BookingId = b.Id,
                Passengers = b.BookingPassengers.Select(p => $"{p.Passenger.FirstName} {p.Passenger.LastName} ({p.Passenger.Type})").ToList(),
                Segments = segs.Select(ToSegment).ToList(),
                Aircraft = string.Join(", ", segs.Select(s => s.FlightSchedule.Flight.Aircraft.Model).Distinct()),
                CardLast4 = b.User.CardLast4 ?? "",
                PaymentMethod = b.Status == BookingStatus.Blocked ? "Not yet charged (seats held, no cost)"
                    : $"Card •••• {b.User.CardLast4} — SIMULATED payment (no real money transferred)",
                BaseFare = b.TotalAmount, SmokingPreference = b.SmokingPreference ? "Smoking" : "Non-smoking",
                RefundRules = RuleRows(), CancellationPolicy = PolicyText(),
                BlockingNumber = b.BlockingNumber, ConfirmationNumber = b.ConfirmationNumber,
                CancellationNumber = b.Cancellations.OrderByDescending(c => c.Id).FirstOrDefault()?.CancellationNumber,
                BlockExpiresLocal = b.BlockExpiresUtc.HasValue ? TimeZoneHelper.ToLocal(b.BlockExpiresUtc.Value, tz) : null,
                IsRoundTrip = b.TripType == TripType.RoundTrip,
                OriginIata = segs.First(x => x.Direction == SegmentDirection.Onward).FlightSchedule.Flight.Route.OriginAirport.IataCode,
                DestinationIata = segs.Last(x => x.Direction == SegmentDirection.Onward).FlightSchedule.Flight.Route.DestinationAirport.IataCode,
                OnwardDate = trip.TravelDate,
                ReturnDate = segs.Where(s => s.Direction == SegmentDirection.Return).Select(s => (DateTime?)TimeZoneHelper.ToLocal(s.FlightSchedule.DepartureUtc, s.FlightSchedule.Flight.Route.OriginAirport.TimeZoneId)).FirstOrDefault(),
                RefundPercent = pct, RefundAmount = Math.Round(b.TotalAmount * pct / 100m, 2),
                CanCancel = future && (b.Status == BookingStatus.Blocked || b.Status == BookingStatus.Confirmed),
                CanConfirmBlock = future && b.Status == BookingStatus.Blocked && b.BlockExpiresUtc > DateTime.UtcNow,
                CanReschedule = future && b.Status == BookingStatus.Confirmed,
                RescheduleBlockedReason = b.Status == BookingStatus.Blocked ? "Blocked tickets cannot be rescheduled. Confirm the ticket first." : null,
                SkyMilesEarned = await _db.SkyMilesTransactions.Where(t => t.BookingId == b.Id).SumAsync(t => (int?)t.Miles, ct) ?? 0
            };
            vm.ReminderText = b.Status != BookingStatus.Blocked ? null
                : b.ReminderStatus == ReminderStatus.Sent ? $"Reminder email sent {b.ReminderSentUtc:dd MMM yyyy HH:mm} UTC."
                : $"A reminder email will be sent on {b.FirstDepartureUtc.AddDays(-_o.ReminderDaysBeforeDeparture):dd MMM yyyy} UTC.";

            vm.Payments.AddRange(b.Payments.Select(p => new PaymentLine { Kind = p.Kind.ToString() + " (simulated)", Status = p.Status.ToString(), Amount = p.Amount, Reference = p.Reference, DateUtc = p.CreatedUtc }));
            vm.Payments.AddRange(refunds.Select(p => new PaymentLine { Kind = p.Kind + " refund (simulated)", Status = p.Status.ToString(), Amount = p.Amount, Reference = p.Reference, DateUtc = p.CreatedUtc, IsRefund = true }));
            vm.Payments = vm.Payments.OrderBy(p => p.DateUtc).ToList();
            vm.History = b.StatusHistory.OrderBy(h => h.CreatedUtc).Select(h => $"{h.CreatedUtc:dd MMM yyyy HH:mm} UTC — {h.Status}: {h.Note}").ToList();
            var seats = await _db.SeatAssignments.AsNoTracking().Where(a => a.BookingSegment.BookingId == b.Id && a.BookingSegment.IsActive)
                .OrderBy(a => a.BookingSegment.Sequence).ThenBy(a => a.PassengerId)
                .Select(a => new { Fn = a.BookingSegment.FlightSchedule.Flight.FlightNumber, Name = a.Passenger.FirstName + " " + a.Passenger.LastName, a.AircraftSeat.Row, a.AircraftSeat.Letter }).ToListAsync(ct);
            vm.SeatLines = seats.Select(x => $"{x.Fn}: {x.Name} {x.Row}{x.Letter}").ToList();
            return vm;
        }

        private List<RefundRuleRow> RuleRows()
        {
            var rules = _pricing.RefundRules.ToList();
            var rows = new List<RefundRuleRow>();
            for (int i = 0; i < rules.Count; i++)
            {
                var r = rules[i];
                string range = r.MinDaysBeforeDeparture == 0 ? $"Less than {rules[i - 1].MinDaysBeforeDeparture} days before departure"
                    : i == 0 ? $"{r.MinDaysBeforeDeparture} or more days before departure"
                    : $"{r.MinDaysBeforeDeparture} to {rules[i - 1].MinDaysBeforeDeparture - 1} days before departure";
                rows.Add(new RefundRuleRow { Range = range, Percent = r.RefundPercent });
            }
            return rows;
        }

        private string PolicyText() => string.Join(" · ", RuleRows().Select(r => $"{r.Range}: {r.Percent}% refundable"));

        public async Task<List<TripViewModel>> StaffSearchAsync(string? query, CancellationToken ct = default)
        {
            var q = Full();
            if (!string.IsNullOrWhiteSpace(query))
            {
                var t = query.Trim(); var u = t.ToUpperInvariant();
                q = q.Where(b => b.BlockingNumber == u || b.ConfirmationNumber == u || b.User.Email!.Contains(t) || b.User.UserName!.Contains(t)
                    || b.User.LastName.Contains(t) || b.User.FirstName.Contains(t)
                    || b.Segments.Any(s => s.FlightSchedule.Flight.FlightNumber == u));
            }
            var list = await q.OrderByDescending(b => b.CreatedUtc).Take(100).ToListAsync(ct);
            return list.Where(b => b.Segments.Count > 0).Select(ToTrip).ToList();
        }

        public async Task<StaffDashboardViewModel> StaffDashboardAsync(CancellationToken ct = default)
        {
            var now = DateTime.UtcNow; var dayStart = now.Date; var dayEnd = dayStart.AddDays(1);
            var vm = new StaffDashboardViewModel
            {
                TodaysFlights = await _db.FlightSchedules.CountAsync(s => s.DepartureUtc >= dayStart && s.DepartureUtc < dayEnd, ct),
                ActiveReservations = await _db.Bookings.CountAsync(b => b.Status == BookingStatus.Confirmed, ct),
                BlockedTickets = await _db.Bookings.CountAsync(b => b.Status == BookingStatus.Blocked, ct),
                PendingCancellations = await _db.Cancellations.CountAsync(c => c.CreatedUtc >= now.AddDays(-7), ct)
            };
            var paid = await _db.PaymentTransactions.Where(p => p.Status == PaymentStatus.Succeeded && p.CreatedUtc >= dayStart).SumAsync(p => (decimal?)p.Amount, ct) ?? 0;
            var refunded = await _db.RefundTransactions.Where(p => p.Status == RefundStatus.Succeeded && p.CreatedUtc >= dayStart).SumAsync(p => (decimal?)p.Amount, ct) ?? 0;
            vm.RevenueToday = paid - refunded;

            var next = await _db.FlightSchedules.AsNoTracking().Where(s => s.DepartureUtc >= now && s.Status != FlightScheduleStatus.Cancelled)
                .OrderBy(s => s.DepartureUtc).Take(8)
                .Select(s => new
                {
                    s.Flight.FlightNumber, O = s.Flight.Route.OriginAirport.IataCode, D = s.Flight.Route.DestinationAirport.IataCode,
                    Tz = s.Flight.Route.OriginAirport.TimeZoneId, s.DepartureUtc, s.Status,
                    Sold = s.Inventory.Sum(i => i.SoldSeats + i.BlockedSeats), Total = s.Inventory.Sum(i => i.TotalSeats)
                }).ToListAsync(ct);
            vm.Departures = next.Select(n => new DepartureRow { FlightNumber = n.FlightNumber, Route = $"{n.O} → {n.D}",
                DepartureLocal = TimeZoneHelper.ToLocal(n.DepartureUtc, n.Tz), Sold = n.Sold, Total = n.Total, Status = n.Status.ToString() }).ToList();
            return vm;
        }

        public Task<List<string>> AffectedEmailsAsync(int scheduleId, CancellationToken ct = default) =>
            _db.BookingSegments.Where(s => s.FlightScheduleId == scheduleId && s.IsActive
                    && (s.Booking.Status == BookingStatus.Confirmed || s.Booking.Status == BookingStatus.Blocked))
                .Select(s => s.Booking.User.Email!).Distinct().ToListAsync(ct);
    }
}
