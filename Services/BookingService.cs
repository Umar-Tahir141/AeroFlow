using AeroFlow.Data;
using AeroFlow.Domain;
using AeroFlow.Infrastructure;
using AeroFlow.Models;
using AeroFlow.Options;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace AeroFlow.Services
{
    public interface IBookingService
    {
        Task<ServiceResult<BookingOutcome>> CreateAsync(CreateBookingRequest req, CancellationToken ct = default);
        Task<ServiceResult<BookingOutcome>> ConfirmBlockAsync(string userId, string blockingNumber, string? staffName = null, CancellationToken ct = default);
        Task<ServiceResult<CancelPreview>> PreviewCancellationAsync(string userId, string reference, bool isStaff = false, CancellationToken ct = default);
        Task<ServiceResult<BookingOutcome>> CancelAsync(string userId, string reference, bool isStaff = false, string? staffName = null, CancellationToken ct = default);
        Task<ServiceResult<BookingOutcome>> RescheduleAsync(string userId, string confirmationNumber, string newOnwardKey, string? newReturnKey, bool isStaff = false, string? staffName = null, CancellationToken ct = default);
        /// <summary>Releases seats of blocks that reached their expiry (14 days before departure).</summary>
        Task<int> ExpireDueBlocksAsync(CancellationToken ct = default);
        bool CanBlock(DateTime firstDepartureUtc, DateTime nowUtc);
        DateTime BlockExpiry(DateTime firstDepartureUtc);
    }

    /// <summary>
    /// All critical reservation operations. Used by BOTH the customer site and the staff interface so
    /// business rules exist in exactly one place. Every operation runs inside a database transaction and
    /// changes seat counts with guarded atomic UPDATE statements, so overbooking is impossible.
    /// </summary>
    public class BookingService : IBookingService
    {
        private readonly ApplicationDbContext _db;
        private readonly IFlightSearchService _search;
        private readonly IPricingService _pricing;
        private readonly IPaymentService _payments;
        private readonly ISkyMilesService _miles;
        private readonly IReminderService _reminders;
        private readonly AeroFlowOptions _o;
        private readonly ILogger<BookingService> _log;
        private readonly ISeatService _seats;

        public BookingService(ApplicationDbContext db, IFlightSearchService search, IPricingService pricing, IPaymentService payments,
            ISkyMilesService miles, IReminderService reminders, IOptions<AeroFlowOptions> o, ILogger<BookingService> log, ISeatService seats)
        { _seats = seats; _db = db; _search = search; _pricing = pricing; _payments = payments; _miles = miles; _reminders = reminders; _o = o.Value; _log = log; }

        public bool CanBlock(DateTime firstDepartureUtc, DateTime nowUtc) =>
            firstDepartureUtc - nowUtc > TimeSpan.FromDays(_o.BlockingMinimumDays);

        public DateTime BlockExpiry(DateTime firstDepartureUtc) => firstDepartureUtc.AddDays(-_o.BlockingMinimumDays);

        // ------------------------------------------------------------------
        // Seat inventory: guarded atomic updates. 0 rows affected = not enough seats.
        // ------------------------------------------------------------------
        private async Task<bool> HoldAsync(int scheduleId, TravelClass cls, int n, bool toSold)
        {
            int c = (int)cls;
            int rows = toSold
                ? await _db.Database.ExecuteSqlInterpolatedAsync($@"UPDATE resv.FlightSeatInventories SET SoldSeats = SoldSeats + {n}
                      WHERE FlightScheduleId = {scheduleId} AND TravelClass = {c} AND TotalSeats - BlockedSeats - SoldSeats >= {n}")
                : await _db.Database.ExecuteSqlInterpolatedAsync($@"UPDATE resv.FlightSeatInventories SET BlockedSeats = BlockedSeats + {n}
                      WHERE FlightScheduleId = {scheduleId} AND TravelClass = {c} AND TotalSeats - BlockedSeats - SoldSeats >= {n}");
            return rows == 1;
        }

        private async Task<bool> ConvertBlockedToSoldAsync(int scheduleId, TravelClass cls, int n)
        {
            int c = (int)cls;
            return 1 == await _db.Database.ExecuteSqlInterpolatedAsync($@"UPDATE resv.FlightSeatInventories
                SET BlockedSeats = BlockedSeats - {n}, SoldSeats = SoldSeats + {n}
                WHERE FlightScheduleId = {scheduleId} AND TravelClass = {c} AND BlockedSeats >= {n}");
        }

        private async Task ReleaseAsync(int scheduleId, TravelClass cls, int n, bool fromSold)
        {
            int c = (int)cls;
            if (fromSold)
                await _db.Database.ExecuteSqlInterpolatedAsync($@"UPDATE resv.FlightSeatInventories SET SoldSeats = SoldSeats - {n}
                    WHERE FlightScheduleId = {scheduleId} AND TravelClass = {c} AND SoldSeats >= {n}");
            else
                await _db.Database.ExecuteSqlInterpolatedAsync($@"UPDATE resv.FlightSeatInventories SET BlockedSeats = BlockedSeats - {n}
                    WHERE FlightScheduleId = {scheduleId} AND TravelClass = {c} AND BlockedSeats >= {n}");
        }

        // ------------------------------------------------------------------
        // Create (block or purchase)
        // ------------------------------------------------------------------
        public async Task<ServiceResult<BookingOutcome>> CreateAsync(CreateBookingRequest req, CancellationToken ct = default)
        {
            int pax = req.Adults + req.Children + req.Seniors;
            if (req.Adults < 1) return ServiceResult<BookingOutcome>.Fail("At least one adult passenger is required.");
            if (pax < 1 || pax > _o.MaxPassengersPerBooking) return ServiceResult<BookingOutcome>.Fail($"A booking can carry 1 to {_o.MaxPassengersPerBooking} passengers.");
            if (req.Passengers.Count != pax) return ServiceResult<BookingOutcome>.Fail("Enter a name for every passenger.");

            var user = await _db.Users.FirstOrDefaultAsync(u => u.Id == req.UserId, ct);
            if (user == null) return ServiceResult<BookingOutcome>.Fail("Only registered customers can book. Please sign in.");

            var onward = await _search.BuildOptionAsync(req.OnwardKey, req.TravelClass, req.Adults, req.Children, req.Seniors, ct);
            if (onward.Option == null) return ServiceResult<BookingOutcome>.Fail(onward.Error!);
            FlightOption? ret = null;
            if (!string.IsNullOrWhiteSpace(req.ReturnKey))
            {
                var r = await _search.BuildOptionAsync(req.ReturnKey, req.TravelClass, req.Adults, req.Children, req.Seniors, ct);
                if (r.Option == null) return ServiceResult<BookingOutcome>.Fail(r.Error!);
                ret = r.Option;
                if (ret.Segments.First().DepartureUtc < onward.Option.Segments.Last().ArrivalUtc.AddMinutes(_o.MinimumLayoverMinutes))
                    return ServiceResult<BookingOutcome>.Fail("The return flight must depart after the onward flight has arrived.");
            }

            var allLegs = onward.Option.Segments.Concat(ret?.Segments ?? new()).ToList();
            var now = DateTime.UtcNow;
            var firstDep = allLegs.First().DepartureUtc;

            bool block = req.Mode == BookingMode.Block;
            if (block && !CanBlock(firstDep, now))
                return ServiceResult<BookingOutcome>.Fail($"Blocking is not available within {_o.BlockingMinimumDays} days of departure. Please purchase the ticket instead.");
            if (!block && string.IsNullOrEmpty(user.CardLast4))
                return ServiceResult<BookingOutcome>.Fail("Add a preferred credit card to your profile before purchasing.");

            var total = onward.Option.TotalPrice + (ret?.TotalPrice ?? 0);

            await using var tx = await _db.Database.BeginTransactionAsync(ct);
            try
            {
                // 1. Seats: every leg must have room for the whole party, or the whole booking fails.
                foreach (var leg in allLegs)
                    if (!await HoldAsync(leg.ScheduleId, req.TravelClass, pax, toSold: !block))
                    { await tx.RollbackAsync(ct); return ServiceResult<BookingOutcome>.Fail($"Not enough seats left on flight {leg.FlightNumber} for {pax} passenger(s)."); }

                // 2. Booking graph
                var booking = new Booking
                {
                    UserId = user.Id, TripType = ret == null ? TripType.OneWay : TripType.RoundTrip, TravelClass = req.TravelClass,
                    SmokingPreference = req.Smoking, Adults = req.Adults, Children = req.Children, Seniors = req.Seniors,
                    TotalAmount = total, TotalDistanceKm = allLegs.Sum(l => l.DistanceKm), FirstDepartureUtc = firstDep,
                    CreatedByStaff = req.StaffName, Status = block ? BookingStatus.Blocked : BookingStatus.Confirmed
                };
                int seq = 1;
                foreach (var l in onward.Option.Segments) booking.Segments.Add(NewSegment(l, SegmentDirection.Onward, seq++, onward.Option.TotalPrice / onward.Option.Segments.Count));
                if (ret != null) foreach (var l in ret.Segments) booking.Segments.Add(NewSegment(l, SegmentDirection.Return, seq++, ret.TotalPrice / ret.Segments.Count));
                foreach (var p in req.Passengers)
                    booking.BookingPassengers.Add(new BookingPassenger { Passenger = new Passenger { FirstName = p.FirstName.Trim(), LastName = p.LastName.Trim(), Type = Enum.Parse<PassengerType>(p.Type) } });

                if (block)
                {
                    booking.BlockingNumber = await UniqueNumberAsync("BLK", ct);
                    booking.BlockExpiresUtc = BlockExpiry(firstDep);
                    // Reminder is due 21 days before departure; if that moment has passed already, send right away.
                    booking.ReminderStatus = ReminderStatus.Pending;
                }
                else
                {
                    booking.ConfirmationNumber = await UniqueNumberAsync("AF", ct);
                    booking.ConfirmedUtc = now;
                    booking.ReminderStatus = ReminderStatus.NotRequired;
                }
                booking.StatusHistory.Add(new BookingStatusHistory { Status = booking.Status, ChangedBy = req.StaffName ?? user.UserName,
                    Note = block ? "Seats blocked at no cost." : "Ticket purchased (simulated payment)." });
                _db.Bookings.Add(booking);
                await _db.SaveChangesAsync(ct);

                // Seats: honour the seats the customer picked, otherwise assign automatically (same cabin, party together).
                var seatRes = await _seats.AssignForBookingAsync(booking.Id, req.SeatPicks, ct);
                if (!seatRes.Success) { await tx.RollbackAsync(ct); return ServiceResult<BookingOutcome>.Fail(seatRes.Error!); }

                // 3. Payment (purchase only). Booking is confirmed ONLY if the simulated charge succeeds.
                if (!block)
                {
                    var pay = await _payments.ChargeAsync(user.CardLast4, total, $"AeroFlow ticket {booking.ConfirmationNumber}");
                    if (!pay.Success)
                    {
                        await tx.RollbackAsync(ct);
                        _db.ChangeTracker.Clear();
                        await RecordFailedPaymentAsync(user, total, pay, PaymentKind.Purchase, ct);
                        return ServiceResult<BookingOutcome>.Fail(pay.Message + " Your seats were not reserved.");
                    }
                    _db.PaymentTransactions.Add(new PaymentTransaction
                    {
                        BookingId = booking.Id, UserId = user.Id, Kind = PaymentKind.Purchase, Status = PaymentStatus.Succeeded,
                        Amount = total, Reference = pay.Reference, CardLast4 = user.CardLast4, IsSimulated = true, Message = pay.Message
                    });
                    await _db.SaveChangesAsync(ct);
                    await _miles.CreditAsync(booking, "Miles earned on purchase");
                }

                await tx.CommitAsync(ct);

                if (block) await _reminders.SendIfDueAsync(booking.Id, ct);   // immediate reminder when already inside 21 days
                var reference = booking.BlockingNumber ?? booking.ConfirmationNumber!;
                return ServiceResult<BookingOutcome>.Ok(new BookingOutcome
                {
                    BookingId = booking.Id, Reference = reference, Status = booking.Status,
                    Message = block
                        ? $"Seats blocked. Your blocking number is {reference}. Confirm before {booking.BlockExpiresUtc:dd MMM yyyy HH:mm} UTC or the block is released."
                        : $"Payment approved (simulated). Your confirmation number is {reference}."
                });
            }
            catch (DbUpdateException ex)
            {
                await tx.RollbackAsync(ct);
                _log.LogError(ex, "Booking failed");
                return ServiceResult<BookingOutcome>.Fail("The booking could not be completed because seats changed at the same moment. Please search again.");
            }
        }

        private BookingSegment NewSegment(FlightSegment l, SegmentDirection dir, int seq, decimal price) => new()
        {
            FlightScheduleId = l.ScheduleId, Direction = dir, Sequence = seq, Price = Math.Round(price, 2), DistanceKm = l.DistanceKm,
            BookedDepartureUtc = l.DepartureUtc, BookedArrivalUtc = l.ArrivalUtc, IsActive = true
        };

        private async Task<string> UniqueNumberAsync(string prefix, CancellationToken ct)
        {
            for (int i = 0; i < 10; i++)
            {
                var n = ReferenceNumber.Generate(prefix);
                bool used = await _db.Bookings.AnyAsync(b => b.BlockingNumber == n || b.ConfirmationNumber == n, ct);
                if (!used) return n;
            }
            throw new InvalidOperationException("Could not generate a unique reference number.");
        }

        private async Task RecordFailedPaymentAsync(ApplicationUser user, decimal amount, PaymentResult pay, PaymentKind kind, CancellationToken ct, int? bookingId = null)
        {
            _db.PaymentTransactions.Add(new PaymentTransaction
            {
                BookingId = bookingId, UserId = user.Id, Kind = kind, Status = PaymentStatus.Failed, Amount = amount,
                Reference = pay.Reference, CardLast4 = user.CardLast4, IsSimulated = true, Message = pay.Message
            });
            await _db.SaveChangesAsync(ct);
        }

        // ------------------------------------------------------------------
        // Lookup helper: customers only see their own bookings; staff see all.
        // ------------------------------------------------------------------
        private IQueryable<Booking> BookingQuery(string userId, bool isStaff, string reference)
        {
            var r = reference.Trim().ToUpperInvariant();
            var q = _db.Bookings.Include(b => b.Segments).ThenInclude(s => s.FlightSchedule).ThenInclude(f => f.Flight).ThenInclude(f => f.Route)
                .Where(b => b.BlockingNumber == r || b.ConfirmationNumber == r);
            return isStaff ? q : q.Where(b => b.UserId == userId);
        }

        // ------------------------------------------------------------------
        // Confirm a blocked ticket (PDF section 14)
        // ------------------------------------------------------------------
        public async Task<ServiceResult<BookingOutcome>> ConfirmBlockAsync(string userId, string blockingNumber, string? staffName = null, CancellationToken ct = default)
        {
            var bn = blockingNumber.Trim().ToUpperInvariant();
            var booking = await BookingQuery(userId, staffName != null, bn).FirstOrDefaultAsync(b => b.BlockingNumber == bn, ct);
            if (booking == null) return ServiceResult<BookingOutcome>.Fail("No blocked ticket was found for that blocking number.");
            if (booking.Status != BookingStatus.Blocked) return ServiceResult<BookingOutcome>.Fail($"This ticket is {booking.Status.ToString().ToLower()} and cannot be confirmed.");
            if (booking.BlockExpiresUtc <= DateTime.UtcNow) return ServiceResult<BookingOutcome>.Fail("This block has expired. Please search again.");

            var user = await _db.Users.FirstAsync(u => u.Id == booking.UserId, ct);
            if (string.IsNullOrEmpty(user.CardLast4)) return ServiceResult<BookingOutcome>.Fail("Add a preferred credit card to the profile before confirming.");

            await using var tx = await _db.Database.BeginTransactionAsync(ct);
            // Re-read inside the transaction guard: only active segments hold blocked seats.
            foreach (var seg in booking.Segments.Where(s => s.IsActive))
                if (!await ConvertBlockedToSoldAsync(seg.FlightScheduleId, booking.TravelClass, booking.PassengerCount))
                { await tx.RollbackAsync(ct); return ServiceResult<BookingOutcome>.Fail("The blocked seats are no longer held. Please search again."); }

            var pay = await _payments.ChargeAsync(user.CardLast4, booking.TotalAmount, $"Confirm blocked ticket {booking.BlockingNumber}");
            if (!pay.Success)
            {
                await tx.RollbackAsync(ct);
                _db.ChangeTracker.Clear();
                await RecordFailedPaymentAsync(user, booking.TotalAmount, pay, PaymentKind.BlockConfirmation, ct, booking.Id);
                return ServiceResult<BookingOutcome>.Fail(pay.Message + " The block was kept; try again or update the card.");
            }

            booking.Status = BookingStatus.Confirmed;
            booking.ConfirmationNumber = await UniqueNumberAsync("AF", ct);
            booking.ConfirmedUtc = DateTime.UtcNow;
            booking.BlockExpiresUtc = null;
            booking.ReminderStatus = ReminderStatus.NotRequired;
            _db.PaymentTransactions.Add(new PaymentTransaction
            {
                BookingId = booking.Id, UserId = user.Id, Kind = PaymentKind.BlockConfirmation, Status = PaymentStatus.Succeeded, Amount = booking.TotalAmount,
                Reference = pay.Reference, CardLast4 = user.CardLast4, IsSimulated = true, Message = pay.Message
            });
            _db.BookingStatusHistories.Add(new BookingStatusHistory { BookingId = booking.Id, Status = BookingStatus.Confirmed,
                ChangedBy = staffName ?? user.UserName, Note = "Blocked ticket confirmed (simulated payment)." });
            await _db.SaveChangesAsync(ct);
            await _miles.CreditAsync(booking, "Miles earned on blocked-ticket confirmation");
            await tx.CommitAsync(ct);

            return ServiceResult<BookingOutcome>.Ok(new BookingOutcome { BookingId = booking.Id, Reference = booking.ConfirmationNumber!, Status = BookingStatus.Confirmed,
                Message = $"Payment approved (simulated). Your confirmation number is {booking.ConfirmationNumber}." });
        }

        // ------------------------------------------------------------------
        // Cancellation (PDF section 16)
        // ------------------------------------------------------------------
        public async Task<ServiceResult<CancelPreview>> PreviewCancellationAsync(string userId, string reference, bool isStaff = false, CancellationToken ct = default)
        {
            var b = await BookingQuery(userId, isStaff, reference).FirstOrDefaultAsync(ct);
            if (b == null) return ServiceResult<CancelPreview>.Fail("Booking not found.");
            return ServiceResult<CancelPreview>.Ok(Preview(b));
        }

        private CancelPreview Preview(Booking b)
        {
            double days = (b.FirstDepartureUtc - DateTime.UtcNow).TotalDays;
            if (b.Status == BookingStatus.Blocked) return new CancelPreview { WasConfirmed = false, DaysBeforeDeparture = days };
            int pct = _pricing.RefundPercent(days);
            return new CancelPreview { WasConfirmed = true, DaysBeforeDeparture = days, RefundPercent = pct, RefundAmount = Math.Round(b.TotalAmount * pct / 100m, 2) };
        }

        public async Task<ServiceResult<BookingOutcome>> CancelAsync(string userId, string reference, bool isStaff = false, string? staffName = null, CancellationToken ct = default)
        {
            var booking = await BookingQuery(userId, isStaff, reference).FirstOrDefaultAsync(ct);
            if (booking == null) return ServiceResult<BookingOutcome>.Fail("Booking not found.");
            if (booking.Status is BookingStatus.Cancelled or BookingStatus.Expired) return ServiceResult<BookingOutcome>.Fail("This booking is already cancelled.");
            if (booking.FirstDepartureUtc <= DateTime.UtcNow) return ServiceResult<BookingOutcome>.Fail("The journey has already started and cannot be cancelled.");

            var user = await _db.Users.FirstAsync(u => u.Id == booking.UserId, ct);
            var prev = Preview(booking);
            bool confirmed = booking.Status == BookingStatus.Confirmed;

            await using var tx = await _db.Database.BeginTransactionAsync(ct);
            // Release seats of every active segment.
            foreach (var seg in booking.Segments.Where(s => s.IsActive))
                await ReleaseAsync(seg.FlightScheduleId, booking.TravelClass, booking.PassengerCount, fromSold: confirmed);
            await _seats.ReleaseSeatsAsync(booking.Id, null, ct);

            var cancellation = new Cancellation
            {
                BookingId = booking.Id, CancellationNumber = ReferenceNumber.Generate("CX"), WasConfirmed = confirmed,
                RefundPercent = prev.RefundPercent, RefundAmount = prev.RefundAmount, CancelledBy = staffName ?? user.UserName
            };
            _db.Cancellations.Add(cancellation);
            await _db.SaveChangesAsync(ct);

            if (confirmed && prev.RefundAmount > 0)
            {
                var refund = await _payments.RefundAsync(user.CardLast4, prev.RefundAmount, $"Cancellation {cancellation.CancellationNumber}");
                if (!refund.Success)
                {
                    // A failed refund is never recorded as successful and the cancellation is not applied.
                    await tx.RollbackAsync(ct);
                    _db.ChangeTracker.Clear();
                    _db.RefundTransactions.Add(new RefundTransaction { BookingId = booking.Id, Kind = RefundKind.Cancellation, Status = RefundStatus.Failed,
                        Amount = prev.RefundAmount, Reference = refund.Reference, Message = refund.Message });
                    await _db.SaveChangesAsync(ct);
                    return ServiceResult<BookingOutcome>.Fail(refund.Message + " The booking was not cancelled.");
                }
                _db.RefundTransactions.Add(new RefundTransaction { BookingId = booking.Id, CancellationId = cancellation.Id, Kind = RefundKind.Cancellation,
                    Status = RefundStatus.Succeeded, Amount = prev.RefundAmount, Reference = refund.Reference, Message = refund.Message });
            }

            booking.Status = BookingStatus.Cancelled;
            booking.CancelledUtc = DateTime.UtcNow;
            booking.BlockExpiresUtc = null;
            booking.ReminderStatus = ReminderStatus.NotRequired;
            _db.BookingStatusHistories.Add(new BookingStatusHistory { BookingId = booking.Id, Status = BookingStatus.Cancelled, ChangedBy = staffName ?? user.UserName,
                Note = confirmed ? $"Confirmed ticket cancelled, {prev.RefundPercent}% refund (simulated)." : "Blocked ticket cancelled, seats released." });
            await _db.SaveChangesAsync(ct);

            if (confirmed)
            {
                int deducted = await _miles.ReverseAsync(booking, "Miles deducted on cancellation");
                cancellation.MilesDeducted = -deducted;
                await _db.SaveChangesAsync(ct);
            }
            await tx.CommitAsync(ct);

            return ServiceResult<BookingOutcome>.Ok(new BookingOutcome { BookingId = booking.Id, Reference = cancellation.CancellationNumber, Status = BookingStatus.Cancelled,
                Message = confirmed
                    ? $"Cancelled. Cancellation number {cancellation.CancellationNumber}. Simulated refund: {prev.RefundAmount:N2} ({prev.RefundPercent}%)."
                    : $"Blocked ticket cancelled. Cancellation number {cancellation.CancellationNumber}. Seats were released." });
        }

        // ------------------------------------------------------------------
        // Reschedule (PDF section 15): confirmed tickets only
        // ------------------------------------------------------------------
        public async Task<ServiceResult<BookingOutcome>> RescheduleAsync(string userId, string confirmationNumber, string newOnwardKey, string? newReturnKey,
            bool isStaff = false, string? staffName = null, CancellationToken ct = default)
        {
            var cn = confirmationNumber.Trim().ToUpperInvariant();
            var booking = await BookingQuery(userId, isStaff, cn).FirstOrDefaultAsync(b => b.ConfirmationNumber == cn, ct);
            if (booking == null) return ServiceResult<BookingOutcome>.Fail("No confirmed ticket was found for that confirmation number.");
            if (booking.Status == BookingStatus.Blocked) return ServiceResult<BookingOutcome>.Fail("Blocked tickets cannot be rescheduled. Confirm the ticket first.");
            if (booking.Status != BookingStatus.Confirmed) return ServiceResult<BookingOutcome>.Fail("Only confirmed tickets can be rescheduled.");
            if (booking.FirstDepartureUtc <= DateTime.UtcNow) return ServiceResult<BookingOutcome>.Fail("The journey has already started and cannot be rescheduled.");
            bool round = booking.TripType == TripType.RoundTrip;
            if (round && string.IsNullOrWhiteSpace(newReturnKey)) return ServiceResult<BookingOutcome>.Fail("Select a return flight for this round-trip ticket.");

            var user = await _db.Users.FirstAsync(u => u.Id == booking.UserId, ct);
            var on = await _search.BuildOptionAsync(newOnwardKey, booking.TravelClass, booking.Adults, booking.Children, booking.Seniors, ct);
            if (on.Option == null) return ServiceResult<BookingOutcome>.Fail(on.Error!);
            FlightOption? ret = null;
            if (round)
            {
                var r = await _search.BuildOptionAsync(newReturnKey!, booking.TravelClass, booking.Adults, booking.Children, booking.Seniors, ct);
                if (r.Option == null) return ServiceResult<BookingOutcome>.Fail(r.Error!);
                ret = r.Option;
                if (ret.Segments.First().DepartureUtc < on.Option.Segments.Last().ArrivalUtc.AddMinutes(_o.MinimumLayoverMinutes))
                    return ServiceResult<BookingOutcome>.Fail("The return flight must depart after the onward flight has arrived.");
            }

            var newLegs = on.Option.Segments.Concat(ret?.Segments ?? new()).ToList();
            decimal newTotal = on.Option.TotalPrice + (ret?.TotalPrice ?? 0);
            decimal diff = newTotal - booking.TotalAmount;
            int pax = booking.PassengerCount;

            var oldActive = booking.Segments.Where(s => s.IsActive).OrderBy(s => s.Sequence).ToList();
            string oldItin = Describe(oldActive);
            string newItin = string.Join(" > ", newLegs.Select(l => $"{l.FlightNumber} {l.FromIata}-{l.ToIata} {l.Departure:dd MMM HH:mm}"));
            string oldNumber = booking.ConfirmationNumber!;

            await using var tx = await _db.Database.BeginTransactionAsync(ct);
            // Previous flights gain seats back, newly selected flights lose them.
            foreach (var s in oldActive) { await ReleaseAsync(s.FlightScheduleId, booking.TravelClass, pax, fromSold: true); s.IsActive = false; }
            await _seats.ReleaseSeatsAsync(booking.Id, oldActive.Select(x => x.Id).ToList(), ct);
            foreach (var l in newLegs)
                if (!await HoldAsync(l.ScheduleId, booking.TravelClass, pax, toSold: true))
                { await tx.RollbackAsync(ct); return ServiceResult<BookingOutcome>.Fail($"Not enough seats on flight {l.FlightNumber}. Nothing was changed."); }

            // Money difference (simulated): higher price is charged, lower price is credited.
            string? payRef = null;
            if (diff > 0)
            {
                var pay = await _payments.ChargeAsync(user.CardLast4, diff, $"Reschedule {oldNumber}");
                if (!pay.Success)
                {
                    await tx.RollbackAsync(ct); _db.ChangeTracker.Clear();
                    await RecordFailedPaymentAsync(user, diff, pay, PaymentKind.RescheduleCharge, ct, booking.Id);
                    return ServiceResult<BookingOutcome>.Fail(pay.Message + " Your ticket was not changed.");
                }
                payRef = pay.Reference;
                _db.PaymentTransactions.Add(new PaymentTransaction { BookingId = booking.Id, UserId = user.Id, Kind = PaymentKind.RescheduleCharge, Status = PaymentStatus.Succeeded,
                    Amount = diff, Reference = pay.Reference, CardLast4 = user.CardLast4, IsSimulated = true, Message = pay.Message });
            }
            else if (diff < 0)
            {
                var refund = await _payments.RefundAsync(user.CardLast4, -diff, $"Reschedule credit {oldNumber}");
                if (!refund.Success)
                {
                    await tx.RollbackAsync(ct); _db.ChangeTracker.Clear();
                    _db.RefundTransactions.Add(new RefundTransaction { BookingId = booking.Id, Kind = RefundKind.RescheduleCredit, Status = RefundStatus.Failed, Amount = -diff, Reference = refund.Reference, Message = refund.Message });
                    await _db.SaveChangesAsync(ct);
                    return ServiceResult<BookingOutcome>.Fail(refund.Message + " Your ticket was not changed.");
                }
                _db.RefundTransactions.Add(new RefundTransaction { BookingId = booking.Id, Kind = RefundKind.RescheduleCredit, Status = RefundStatus.Succeeded,
                    Amount = -diff, Reference = refund.Reference, Message = refund.Message });
            }

            // Replace segments; old ones stay (inactive) so history is preserved.
            int seq = (booking.Segments.Max(s => (int?)s.Sequence) ?? 0) + 1;
            foreach (var l in on.Option.Segments) booking.Segments.Add(NewSegment(l, SegmentDirection.Onward, seq++, on.Option.TotalPrice / on.Option.Segments.Count));
            if (ret != null) foreach (var l in ret.Segments) booking.Segments.Add(NewSegment(l, SegmentDirection.Return, seq++, ret.TotalPrice / ret.Segments.Count));

            booking.TotalAmount = newTotal;
            booking.TotalDistanceKm = newLegs.Sum(l => l.DistanceKm);
            booking.FirstDepartureUtc = newLegs.First().DepartureUtc;
            booking.ConfirmationNumber = await UniqueNumberAsync("AF", ct);   // new confirmation number

            var history = new RescheduleHistory
            {
                BookingId = booking.Id, OldConfirmationNumber = oldNumber, NewConfirmationNumber = booking.ConfirmationNumber,
                OldItinerary = Trunc(oldItin), NewItinerary = Trunc(newItin), OldAmount = booking.TotalAmount - diff, NewAmount = newTotal,
                FareDifference = diff, PerformedBy = staffName ?? user.UserName
            };
            _db.RescheduleHistories.Add(history);
            _db.BookingStatusHistories.Add(new BookingStatusHistory { BookingId = booking.Id, Status = BookingStatus.Confirmed, ChangedBy = staffName ?? user.UserName,
                Note = $"Rescheduled. New confirmation {booking.ConfirmationNumber}; fare difference {diff:N2} (simulated)." });
            await _db.SaveChangesAsync(ct);

            await _seats.AssignForBookingAsync(booking.Id, null, ct);   // seats on the new flights
            await _miles.AdjustAsync(booking, _miles.Calculate(booking.TotalDistanceKm, pax), $"ADJ:{booking.Id}:{history.Id}", "Miles adjusted after reschedule");
            await tx.CommitAsync(ct);

            return ServiceResult<BookingOutcome>.Ok(new BookingOutcome { BookingId = booking.Id, Reference = booking.ConfirmationNumber!, Status = BookingStatus.Confirmed,
                Message = $"Rescheduled. New confirmation number {booking.ConfirmationNumber}. " +
                          (diff > 0 ? $"Additional simulated charge: {diff:N2}." : diff < 0 ? $"Simulated credit: {-diff:N2}." : "No fare difference.") });
        }

        private static string Describe(List<BookingSegment> segs) =>
            string.Join(" > ", segs.Select(s => $"{s.FlightSchedule.Flight.FlightNumber} {s.BookedDepartureUtc:dd MMM HH:mm} UTC"));
        private static string Trunc(string s) => s.Length <= 1000 ? s : s[..1000];

        // ------------------------------------------------------------------
        // Automatic expiry of blocked bookings
        // ------------------------------------------------------------------
        public async Task<int> ExpireDueBlocksAsync(CancellationToken ct = default)
        {
            var now = DateTime.UtcNow;
            var due = await _db.Bookings.Include(b => b.Segments)
                .Where(b => b.Status == BookingStatus.Blocked && b.BlockExpiresUtc != null && b.BlockExpiresUtc <= now).ToListAsync(ct);
            int count = 0;
            foreach (var b in due)
            {
                await using var tx = await _db.Database.BeginTransactionAsync(ct);
                foreach (var s in b.Segments.Where(s => s.IsActive)) await ReleaseAsync(s.FlightScheduleId, b.TravelClass, b.PassengerCount, fromSold: false);
                await _seats.ReleaseSeatsAsync(b.Id, null, ct);
                b.Status = BookingStatus.Expired;
                b.CancelledUtc = now;
                b.ReminderStatus = ReminderStatus.NotRequired;
                _db.BookingStatusHistories.Add(new BookingStatusHistory { BookingId = b.Id, Status = BookingStatus.Expired, ChangedBy = "system", Note = "Block expired automatically; seats released." });
                await _db.SaveChangesAsync(ct);
                await tx.CommitAsync(ct);
                count++;
            }
            return count;
        }
    }
}
