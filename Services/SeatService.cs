using AeroFlow.Data;
using AeroFlow.Domain;
using AeroFlow.Infrastructure;
using AeroFlow.Models;
using Microsoft.EntityFrameworkCore;

namespace AeroFlow.Services
{
    public interface ISeatService
    {
        Task<SeatMapModel?> BuildMapAsync(int scheduleId, TravelClass? selectable, ICollection<int>? mineSeatIds, bool includeNames, CancellationToken ct = default);
        /// <summary>Gives every passenger of a booking a seat on every active segment (honouring picks, otherwise automatic).</summary>
        Task<ServiceResult<string>> AssignForBookingAsync(int bookingId, IReadOnlyList<string>? picks, CancellationToken ct = default);
        Task ReleaseSeatsAsync(int bookingId, IReadOnlyCollection<int>? segmentIds, CancellationToken ct = default);
        Task<ServiceResult<BookingSeatsViewModel>> BookingSeatsAsync(string userId, string reference, bool isStaff, CancellationToken ct = default);
        Task<ServiceResult<string>> ChangeSeatAsync(string userId, bool isStaff, string reference, int segmentId, int passengerId, int seatId, CancellationToken ct = default);
        Task<FlightSeatMapVm?> FlightMapAsync(int scheduleId, CancellationToken ct = default);
        Task<AircraftLayoutVm?> LayoutAsync(int aircraftId, CancellationToken ct = default);
        Task<ServiceResult<string>> SaveLayoutAsync(int aircraftId, List<SeatEdit> seats, string staff, CancellationToken ct = default);
    }

    /// <summary>
    /// Seat maps: drawing a flight's cabin with free/taken seats, assigning and changing seats, and the admin
    /// seat-map editor (class per seat, add/remove seats). Capacity per class is still guarded by the inventory
    /// counters; seat rows here give each passenger a concrete seat.
    /// </summary>
    public class SeatService : ISeatService
    {
        private readonly ApplicationDbContext _db;
        public SeatService(ApplicationDbContext db) => _db = db;

        // ------------------------------------------------------------------ map drawing
        public async Task<SeatMapModel?> BuildMapAsync(int scheduleId, TravelClass? selectable, ICollection<int>? mine, bool includeNames, CancellationToken ct = default)
        {
            var s = await _db.FlightSchedules.AsNoTracking().Where(x => x.Id == scheduleId).Select(x => new
            {
                x.Flight.AircraftId, x.Flight.FlightNumber, x.Flight.Aircraft.Model, x.DepartureUtc,
                O = x.Flight.Route.OriginAirport.IataCode, D = x.Flight.Route.DestinationAirport.IataCode, Tz = x.Flight.Route.OriginAirport.TimeZoneId
            }).FirstOrDefaultAsync(ct);
            if (s == null) return null;

            var seats = await _db.AircraftSeats.AsNoTracking().Where(a => a.AircraftId == s.AircraftId).OrderBy(a => a.Row).ThenBy(a => a.Letter).ToListAsync(ct);
            var taken = (await _db.SeatAssignments.AsNoTracking().Where(a => a.FlightScheduleId == scheduleId)
                .Select(a => new { a.AircraftSeatId, Name = a.Passenger.FirstName + " " + a.Passenger.LastName }).ToListAsync(ct))
                .ToDictionary(t => t.AircraftSeatId, t => t.Name);

            var map = new SeatMapModel
            {
                ScheduleId = scheduleId, FlightNumber = s.FlightNumber, Route = $"{s.O} → {s.D}", Aircraft = s.Model,
                DepartureLocal = TimeZoneHelper.ToLocal(s.DepartureUtc, s.Tz), SelectableClass = selectable?.ToString() ?? "",
                Letters = seats.Select(a => a.Letter).Union(new[] { "A", "B", "C", "D", "E", "F" }).Distinct().OrderBy(l => l).ToList()
            };
            map.AisleBefore = map.Letters.Contains("D") ? "D" : "";

            int prev = 0;
            foreach (var g in seats.GroupBy(a => a.Row))
            {
                var row = new SeatRowModel { Row = g.Key, GapBefore = prev != 0 && g.Key > prev + 1 };
                prev = g.Key;
                foreach (var a in g)
                {
                    bool isTaken = taken.ContainsKey(a.Id);
                    bool isMine = isTaken && mine != null && mine.Contains(a.Id);
                    string state = isMine ? "mine" : isTaken ? "taken" : (selectable.HasValue && a.TravelClass != selectable.Value ? "other" : "free");
                    // A seat of another cabin that is also occupied is shown as taken; free seats of another cabin as "other".
                    if (isTaken && !isMine) state = "taken";
                    row.Cells[a.Letter] = new SeatCell
                    {
                        Id = a.Id, Row = a.Row, Letter = a.Letter, Class = a.TravelClass.ToString(), Smoking = a.IsSmokingSection, State = state,
                        Occupant = includeNames && isTaken ? taken[a.Id] : null
                    };
                }
                map.Rows.Add(row);
            }
            foreach (var g in seats.GroupBy(a => a.TravelClass))
            {
                map.TotalByClass[g.Key.ToString()] = g.Count();
                map.FreeByClass[g.Key.ToString()] = g.Count(a => !taken.ContainsKey(a.Id));
            }
            return map;
        }

        // ------------------------------------------------------------------ assignment
        public async Task<ServiceResult<string>> AssignForBookingAsync(int bookingId, IReadOnlyList<string>? picks, CancellationToken ct = default)
        {
            var bk = await _db.Bookings.AsNoTracking().Where(b => b.Id == bookingId).Select(b => new { b.TravelClass, b.SmokingPreference }).FirstOrDefaultAsync(ct);
            if (bk == null) return ServiceResult<string>.Fail("Booking not found.");
            var paxIds = await _db.BookingPassengers.AsNoTracking().Where(bp => bp.BookingId == bookingId).OrderBy(bp => bp.PassengerId).Select(bp => bp.PassengerId).ToListAsync(ct);
            var segs = await _db.BookingSegments.AsNoTracking().Where(s => s.BookingId == bookingId && s.IsActive)
                .Select(s => new { s.Id, s.FlightScheduleId, AircraftId = s.FlightSchedule.Flight.AircraftId }).ToListAsync(ct);

            // picks look like "scheduleId:passengerIndex:seatId"
            var pickMap = new Dictionary<(int Sched, int Pax), int>();
            foreach (var p in picks ?? Array.Empty<string>())
            {
                var parts = p.Split(':');
                if (parts.Length == 3 && int.TryParse(parts[0], out var a) && int.TryParse(parts[1], out var b) && int.TryParse(parts[2], out var c)) pickMap[(a, b)] = c;
            }

            foreach (var seg in segs)
            {
                var have = (await _db.SeatAssignments.Where(a => a.BookingSegmentId == seg.Id).Select(a => a.PassengerId).ToListAsync(ct)).ToHashSet();
                var need = paxIds.Where(p => !have.Contains(p)).ToList();
                if (need.Count == 0) continue;

                var takenIds = (await _db.SeatAssignments.Where(a => a.FlightScheduleId == seg.FlightScheduleId).Select(a => a.AircraftSeatId).ToListAsync(ct)).ToHashSet();
                var free = (await _db.AircraftSeats.AsNoTracking().Where(a => a.AircraftId == seg.AircraftId && a.TravelClass == bk.TravelClass)
                    .OrderBy(a => a.Row).ThenBy(a => a.Letter).ToListAsync(ct)).Where(a => !takenIds.Contains(a.Id)).ToList();

                var chosen = new Dictionary<int, AircraftSeat>();
                for (int i = 0; i < paxIds.Count; i++)
                {
                    if (!need.Contains(paxIds[i]) || !pickMap.TryGetValue((seg.FlightScheduleId, i), out var seatId)) continue;
                    var seat = free.FirstOrDefault(f => f.Id == seatId);
                    if (seat == null) return ServiceResult<string>.Fail("A seat you selected is no longer available (or is in another cabin). Please choose your seats again.");
                    if (chosen.Values.Any(c => c.Id == seatId)) return ServiceResult<string>.Fail("The same seat was selected for two passengers.");
                    chosen[paxIds[i]] = seat;
                }

                // Everyone without a pick: keep the party together in one row when possible, preferring the requested smoking section.
                var rest = need.Where(p => !chosen.ContainsKey(p)).ToList();
                if (rest.Count > 0)
                {
                    var pool = free.Where(f => chosen.Values.All(c => c.Id != f.Id))
                        .OrderBy(f => f.IsSmokingSection == bk.SmokingPreference ? 0 : 1).ThenBy(f => f.Row).ThenBy(f => f.Letter).ToList();
                    var group = pool.GroupBy(f => f.Row).Select(g => g.ToList()).FirstOrDefault(g => g.Count >= rest.Count);
                    var pickList = (group ?? pool).Take(rest.Count).ToList();
                    for (int i = 0; i < pickList.Count; i++) chosen[rest[i]] = pickList[i];
                }

                foreach (var (paxId, seat) in chosen)
                    _db.SeatAssignments.Add(new SeatAssignment { BookingSegmentId = seg.Id, PassengerId = paxId, FlightScheduleId = seg.FlightScheduleId, AircraftSeatId = seat.Id });
            }
            await _db.SaveChangesAsync(ct);
            return ServiceResult<string>.Ok("");
        }

        public Task ReleaseSeatsAsync(int bookingId, IReadOnlyCollection<int>? segmentIds, CancellationToken ct = default)
        {
            var q = _db.SeatAssignments.Where(a => a.BookingSegment.BookingId == bookingId);
            if (segmentIds != null) { var ids = segmentIds.ToList(); q = q.Where(a => ids.Contains(a.BookingSegmentId)); }
            return q.ExecuteDeleteAsync(ct);
        }

        // ------------------------------------------------------------------ booking seat page
        public async Task<ServiceResult<BookingSeatsViewModel>> BookingSeatsAsync(string userId, string reference, bool isStaff, CancellationToken ct = default)
        {
            var r = reference.Trim().ToUpperInvariant();
            var q = _db.Bookings.AsNoTracking().Where(b => b.BlockingNumber == r || b.ConfirmationNumber == r);
            if (!isStaff) q = q.Where(b => b.UserId == userId);
            var bk = await q.Select(b => new { b.Id, b.Status, b.TravelClass, b.FirstDepartureUtc, b.BlockingNumber, b.ConfirmationNumber }).FirstOrDefaultAsync(ct);
            if (bk == null) return ServiceResult<BookingSeatsViewModel>.Fail("Booking not found.");
            if (bk.Status != BookingStatus.Blocked && bk.Status != BookingStatus.Confirmed) return ServiceResult<BookingSeatsViewModel>.Fail("Seats can only be viewed or changed on blocked or confirmed bookings.");
            if (bk.FirstDepartureUtc <= DateTime.UtcNow) return ServiceResult<BookingSeatsViewModel>.Fail("The journey has already started.");

            await AssignForBookingAsync(bk.Id, null, ct);   // older bookings (made before seat maps) get seats now

            var segs = await _db.BookingSegments.AsNoTracking().Where(s => s.BookingId == bk.Id && s.IsActive).OrderBy(s => s.Sequence)
                .Select(s => new { s.Id, s.FlightScheduleId, Fn = s.FlightSchedule.Flight.FlightNumber, O = s.FlightSchedule.Flight.Route.OriginAirport.IataCode, D = s.FlightSchedule.Flight.Route.DestinationAirport.IataCode }).ToListAsync(ct);
            var assigned = await _db.SeatAssignments.AsNoTracking().Where(a => a.BookingSegment.BookingId == bk.Id)
                .Select(a => new { a.BookingSegmentId, a.PassengerId, a.AircraftSeatId, a.AircraftSeat.Row, a.AircraftSeat.Letter }).ToListAsync(ct);
            var pax = await _db.BookingPassengers.AsNoTracking().Where(bp => bp.BookingId == bk.Id).OrderBy(bp => bp.PassengerId)
                .Select(bp => new { bp.PassengerId, Name = bp.Passenger.FirstName + " " + bp.Passenger.LastName }).ToListAsync(ct);

            var vm = new BookingSeatsViewModel { Reference = bk.ConfirmationNumber ?? bk.BlockingNumber ?? "", TravelClass = bk.TravelClass.ToString(), Status = bk.Status.ToString(), IsStaff = isStaff };
            foreach (var s in segs)
            {
                var mine = assigned.Where(a => a.BookingSegmentId == s.Id).ToList();
                var map = await BuildMapAsync(s.FlightScheduleId, bk.TravelClass, mine.Select(m => m.AircraftSeatId).ToList(), isStaff, ct);
                if (map == null) continue;
                vm.Panels.Add(new SegmentSeatPanel
                {
                    SegmentId = s.Id, Title = $"{s.Fn} · {s.O} → {s.D}", Map = map,
                    Pax = pax.Select(p => { var a = mine.FirstOrDefault(m => m.PassengerId == p.PassengerId);
                        return new PaxSeat { PassengerId = p.PassengerId, Name = p.Name, SeatId = a?.AircraftSeatId, SeatLabel = a == null ? null : $"{a.Row}{a.Letter}" }; }).ToList()
                });
            }
            return ServiceResult<BookingSeatsViewModel>.Ok(vm);
        }

        public async Task<ServiceResult<string>> ChangeSeatAsync(string userId, bool isStaff, string reference, int segmentId, int passengerId, int seatId, CancellationToken ct = default)
        {
            var r = reference.Trim().ToUpperInvariant();
            var q = _db.SeatAssignments.Where(a => a.BookingSegmentId == segmentId && a.PassengerId == passengerId
                && (a.BookingSegment.Booking.BlockingNumber == r || a.BookingSegment.Booking.ConfirmationNumber == r));
            if (!isStaff) q = q.Where(a => a.BookingSegment.Booking.UserId == userId);
            var asg = await q.Include(a => a.BookingSegment).ThenInclude(s => s.Booking).FirstOrDefaultAsync(ct);
            if (asg == null) return ServiceResult<string>.Fail("Seat assignment not found.");
            var bk = asg.BookingSegment.Booking;
            if (bk.Status != BookingStatus.Blocked && bk.Status != BookingStatus.Confirmed) return ServiceResult<string>.Fail("This booking is no longer active.");
            if (bk.FirstDepartureUtc <= DateTime.UtcNow) return ServiceResult<string>.Fail("The journey has already started.");

            var aircraftId = await _db.FlightSchedules.Where(s => s.Id == asg.FlightScheduleId).Select(s => s.Flight.AircraftId).FirstAsync(ct);
            var seat = await _db.AircraftSeats.AsNoTracking().FirstOrDefaultAsync(s => s.Id == seatId, ct);
            if (seat == null || seat.AircraftId != aircraftId) return ServiceResult<string>.Fail("That seat does not exist on this aircraft.");
            if (seat.TravelClass != bk.TravelClass) return ServiceResult<string>.Fail($"That seat is in another cabin. This booking is in {bk.TravelClass} class.");
            if (seat.Id == asg.AircraftSeatId) return ServiceResult<string>.Ok("That is already your seat.");
            if (await _db.SeatAssignments.AnyAsync(a => a.FlightScheduleId == asg.FlightScheduleId && a.AircraftSeatId == seatId, ct)) return ServiceResult<string>.Fail("That seat is already taken.");

            asg.AircraftSeatId = seatId;
            try { await _db.SaveChangesAsync(ct); }
            catch (DbUpdateException) { return ServiceResult<string>.Fail("That seat was just taken by someone else. Please pick another."); }
            return ServiceResult<string>.Ok($"Seat changed to {seat.Row}{seat.Letter}.");
        }

        public async Task<FlightSeatMapVm?> FlightMapAsync(int scheduleId, CancellationToken ct = default)
        {
            var map = await BuildMapAsync(scheduleId, null, null, true, ct);
            if (map == null) return null;
            var occ = await _db.SeatAssignments.AsNoTracking().Where(a => a.FlightScheduleId == scheduleId).OrderBy(a => a.AircraftSeat.Row).ThenBy(a => a.AircraftSeat.Letter)
                .Select(a => new { a.AircraftSeat.Row, a.AircraftSeat.Letter, Class = a.AircraftSeat.TravelClass, Name = a.Passenger.FirstName + " " + a.Passenger.LastName,
                    Ref = a.BookingSegment.Booking.ConfirmationNumber ?? a.BookingSegment.Booking.BlockingNumber }).ToListAsync(ct);
            return new FlightSeatMapVm { Map = map, Occupants = occ.Select(o => new FlightSeatRow { Seat = $"{o.Row}{o.Letter}", Class = o.Class.ToString(), Passenger = o.Name, BookingRef = o.Ref ?? "" }).ToList() };
        }

        // ------------------------------------------------------------------ admin seat-map editor
        public async Task<AircraftLayoutVm?> LayoutAsync(int aircraftId, CancellationToken ct = default)
        {
            var a = await _db.Aircraft.AsNoTracking().Include(x => x.Airline).Include(x => x.Seats).FirstOrDefaultAsync(x => x.Id == aircraftId, ct);
            if (a == null) return null;
            return new AircraftLayoutVm
            {
                AircraftId = a.Id, Registration = a.Registration, Model = a.Model, Airline = a.Airline.Name,
                Seats = a.Seats.OrderBy(s => s.Row).ThenBy(s => s.Letter).Select(s => new SeatEdit { Row = s.Row, Letter = s.Letter, Class = s.TravelClass.ToString(), Smoking = s.IsSmokingSection }).ToList()
            };
        }

        public async Task<ServiceResult<string>> SaveLayoutAsync(int aircraftId, List<SeatEdit> edits, string staff, CancellationToken ct = default)
        {
            if (edits.Count == 0) return ServiceResult<string>.Fail("An aircraft needs at least one seat.");
            if (edits.Count > 700) return ServiceResult<string>.Fail("A layout can have at most 700 seats.");
            foreach (var e in edits)
            {
                e.Letter = (e.Letter ?? "").Trim().ToUpperInvariant();
                if (e.Row < 1 || e.Row > 99 || e.Letter.Length != 1 || e.Letter[0] < 'A' || e.Letter[0] > 'K') return ServiceResult<string>.Fail($"Invalid seat {e.Row}{e.Letter}. Rows are 1-99 and letters A-K.");
                if (!Enum.TryParse<TravelClass>(e.Class, out _)) return ServiceResult<string>.Fail($"Invalid cabin class for seat {e.Row}{e.Letter}.");
            }
            if (edits.GroupBy(e => (e.Row, e.Letter)).Any(g => g.Count() > 1)) return ServiceResult<string>.Fail("Two seats share the same row and letter.");

            var ac = await _db.Aircraft.Include(a => a.Seats).FirstOrDefaultAsync(a => a.Id == aircraftId, ct);
            if (ac == null) return ServiceResult<string>.Fail("Aircraft not found.");
            var now = DateTime.UtcNow;
            var existing = ac.Seats.ToDictionary(s => (s.Row, s.Letter));
            var wanted = edits.ToDictionary(e => (e.Row, e.Letter));

            var removed = existing.Where(kv => !wanted.ContainsKey(kv.Key)).Select(kv => kv.Value).ToList();
            var changed = existing.Where(kv => wanted.TryGetValue(kv.Key, out var w) && Enum.Parse<TravelClass>(w.Class) != kv.Value.TravelClass).Select(kv => kv.Value).ToList();

            // Seats that carry a passenger on a flight that has not departed cannot be removed or moved to another cabin.
            var touchedIds = removed.Concat(changed).Select(s => s.Id).ToList();
            if (touchedIds.Count > 0)
            {
                var blocked = await _db.SeatAssignments.AsNoTracking().Where(a => touchedIds.Contains(a.AircraftSeatId) && a.FlightSchedule.DepartureUtc > now)
                    .Select(a => a.AircraftSeatId).Distinct().ToListAsync(ct);
                if (blocked.Count > 0)
                {
                    var labels = ac.Seats.Where(s => blocked.Contains(s.Id)).Select(s => s.Label).Take(8);
                    return ServiceResult<string>.Fail($"Seat(s) {string.Join(", ", labels)} are assigned to passengers on upcoming flights. Move those passengers first (Reservations → Seat map), then edit the seat.");
                }
            }

            await using var tx = await _db.Database.BeginTransactionAsync(ct);
            // History of departed flights does not block an edit; drop it for seats being removed/moved.
            if (touchedIds.Count > 0) await _db.SeatAssignments.Where(a => touchedIds.Contains(a.AircraftSeatId)).ExecuteDeleteAsync(ct);
            _db.AircraftSeats.RemoveRange(removed);
            foreach (var kv in existing)
                if (wanted.TryGetValue(kv.Key, out var w)) { kv.Value.TravelClass = Enum.Parse<TravelClass>(w.Class); kv.Value.IsSmokingSection = w.Smoking; }
            foreach (var w in edits.Where(e => !existing.ContainsKey((e.Row, e.Letter))))
                ac.Seats.Add(new AircraftSeat { AircraftId = ac.Id, Row = w.Row, Letter = w.Letter, TravelClass = Enum.Parse<TravelClass>(w.Class), IsSmokingSection = w.Smoking });
            await _db.SaveChangesAsync(ct);

            // Capacity of every future flight on this aircraft follows the new layout (never below what is already sold or blocked).
            var totals = edits.GroupBy(e => Enum.Parse<TravelClass>(e.Class)).ToDictionary(g => g.Key, g => g.Count());
            var schedules = await _db.FlightSchedules.Include(s => s.Inventory).Where(s => s.Flight.AircraftId == aircraftId && s.DepartureUtc > now).ToListAsync(ct);
            foreach (var sch in schedules)
                foreach (var cls in Enum.GetValues<TravelClass>())
                {
                    int total = totals.GetValueOrDefault(cls);
                    var inv = sch.Inventory.FirstOrDefault(i => i.TravelClass == cls);
                    if (inv == null) { if (total > 0) sch.Inventory.Add(new FlightSeatInventory { TravelClass = cls, TotalSeats = total }); continue; }
                    if (total < inv.BlockedSeats + inv.SoldSeats)
                    {
                        await tx.RollbackAsync(ct);
                        return ServiceResult<string>.Fail($"Flight {sch.Id} already has {inv.BlockedSeats + inv.SoldSeats} {cls} seats sold or held; the new layout only has {total}. Nothing was changed.");
                    }
                    inv.TotalSeats = total;
                }
            _db.StaffActionLogs.Add(new StaffActionLog { StaffUserId = "", StaffName = staff, Action = "EditSeatMap",
                Details = $"{ac.Registration}: {edits.Count} seats (+{edits.Count(e => !existing.ContainsKey((e.Row, e.Letter)))} / -{removed.Count} / class changes {changed.Count})" });
            try { await _db.SaveChangesAsync(ct); await tx.CommitAsync(ct); }
            catch (DbUpdateException) { await tx.RollbackAsync(ct); return ServiceResult<string>.Fail("The seat map could not be saved because a booking changed at the same moment. Please try again."); }

            return ServiceResult<string>.Ok($"Seat map saved: {edits.Count} seats. Capacity of {schedules.Count} upcoming flights was updated.");
        }
    }
}
