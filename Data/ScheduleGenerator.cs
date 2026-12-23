using AeroFlow.Domain;
using AeroFlow.Infrastructure;
using AeroFlow.Options;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace AeroFlow.Data
{
    public interface IScheduleGenerator
    {
        /// <summary>Creates dated FlightSchedules + seat inventory up to the horizon. Safe to call repeatedly.</summary>
        Task<int> EnsureHorizonAsync(CancellationToken ct = default);
    }

    /// <summary>
    /// Expands recurring Flights into dated schedules (UTC) for the next N days. Idempotent: the unique
    /// index (FlightId, DepartureUtc) plus an in-memory existence check means re-running never duplicates rows.
    /// </summary>
    public class ScheduleGenerator : IScheduleGenerator
    {
        private readonly ApplicationDbContext _db;
        private readonly AeroFlowOptions _o;
        public ScheduleGenerator(ApplicationDbContext db, IOptions<AeroFlowOptions> o) { _db = db; _o = o.Value; }

        public async Task<int> EnsureHorizonAsync(CancellationToken ct = default)
        {
            var today = DateTime.UtcNow.Date;
            var horizon = today.AddDays(_o.ScheduleHorizonDays);

            var flights = await _db.Flights.AsNoTracking().Where(f => f.IsActive)
                .Select(f => new { f.Id, f.LocalDepartureTime, f.DurationMinutes, f.OperatingDays, f.AircraftId, Tz = f.Route.OriginAirport.TimeZoneId }).ToListAsync(ct);

            // Seat counts per aircraft and class become the inventory totals.
            var seatCounts = (await _db.AircraftSeats.GroupBy(s => new { s.AircraftId, s.TravelClass })
                .Select(g => new { g.Key.AircraftId, g.Key.TravelClass, N = g.Count() }).ToListAsync(ct))
                .ToLookup(x => x.AircraftId);

            var existing = (await _db.FlightSchedules.AsNoTracking().Where(s => s.DepartureUtc >= today.AddDays(-1))
                .Select(s => new { s.FlightId, s.DepartureUtc }).ToListAsync(ct))
                .Select(x => (x.FlightId, x.DepartureUtc)).ToHashSet();

            int created = 0;
            foreach (var f in flights)
            {
                for (var day = today; day <= horizon; day = day.AddDays(1))
                {
                    int bit = 1 << (int)day.DayOfWeek;                       // Sunday = 1 ... Saturday = 64
                    if ((f.OperatingDays & bit) == 0) continue;
                    var dep = TimeZoneHelper.ToUtc(day + f.LocalDepartureTime, f.Tz);
                    if (existing.Contains((f.Id, dep))) continue;

                    var sched = new FlightSchedule
                    {
                        FlightId = f.Id, DepartureUtc = dep, ArrivalUtc = dep.AddMinutes(f.DurationMinutes),
                        OriginalDepartureUtc = dep, OriginalArrivalUtc = dep.AddMinutes(f.DurationMinutes), Status = FlightScheduleStatus.Scheduled
                    };
                    foreach (var c in seatCounts[f.AircraftId])
                        sched.Inventory.Add(new FlightSeatInventory { TravelClass = c.TravelClass, TotalSeats = c.N });
                    _db.FlightSchedules.Add(sched);
                    existing.Add((f.Id, dep));
                    created++;

                    if (created % 400 == 0) { await _db.SaveChangesAsync(ct); _db.ChangeTracker.Clear(); }
                }
            }
            await _db.SaveChangesAsync(ct);
            _db.ChangeTracker.Clear();
            return created;
        }
    }
}
