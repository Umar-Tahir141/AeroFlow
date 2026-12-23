using AeroFlow.Data;
using AeroFlow.Domain;
using AeroFlow.Infrastructure;
using AeroFlow.Models;
using AeroFlow.Options;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace AeroFlow.Services
{
    public record SearchRequest(IReadOnlyList<int> OriginAirportIds, IReadOnlyList<int> DestinationAirportIds,
        DateTime FromLocalDate, DateTime ToLocalDate, TravelClass TravelClass, int Adults, int Children, int Seniors, string Sort);

    public interface IFlightSearchService
    {
        /// <summary>Direct + connecting journeys (max three legs, min 90-minute layover), sorted by price or duration.</summary>
        Task<List<FlightOption>> SearchAsync(SearchRequest request, CancellationToken ct = default);
        /// <summary>Rebuilds and validates one journey from its schedule-id key (used by booking and rescheduling).</summary>
        Task<(FlightOption? Option, string? Error)> BuildOptionAsync(string key, TravelClass cls, int adults, int children, int seniors, CancellationToken ct = default);
        /// <summary>PDF section 19: lookup by flight number and date, no login needed.</summary>
        Task<FlightOption?> LookupFlightAsync(string flightNumber, DateTime localDate, CancellationToken ct = default);
        string CancellationPolicyText();
    }

    /// <summary>
    /// Database-driven route search. One query loads the candidate legs in a time window, then a
    /// depth-first search builds chronologically valid itineraries (see Docs/Algorithms.md).
    /// </summary>
    public class FlightSearchService : IFlightSearchService
    {
        /// <summary>Lightweight projection of a FlightSchedule; avoids loading full entity graphs.</summary>
        private sealed class Leg
        {
            public int ScheduleId { get; set; }
            public string FlightNumber { get; set; } = "";
            public string Aircraft { get; set; } = "";
            public string Airline { get; set; } = "";
            public int OriginId { get; set; }
            public int DestId { get; set; }
            public string OriginIata { get; set; } = "";
            public string DestIata { get; set; } = "";
            public string OriginCity { get; set; } = "";
            public string DestCity { get; set; } = "";
            public string OriginTz { get; set; } = "";
            public string DestTz { get; set; } = "";
            public DateTime DepUtc { get; set; }
            public DateTime ArrUtc { get; set; }
            public double DistanceKm { get; set; }
            public int Available { get; set; }
            public decimal BaseFare { get; set; }
            public FlightScheduleStatus Status { get; set; }
        }

        private readonly ApplicationDbContext _db;
        private readonly IPricingService _pricing;
        private readonly AeroFlowOptions _o;

        public FlightSearchService(ApplicationDbContext db, IPricingService pricing, IOptions<AeroFlowOptions> o)
        { _db = db; _pricing = pricing; _o = o.Value; }

        private IQueryable<Leg> LegQuery(TravelClass cls) =>
            _db.FlightSchedules.AsNoTracking()
                .Where(s => s.Status != FlightScheduleStatus.Cancelled && s.Flight.IsActive && s.Flight.Route.IsActive)
                .Select(s => new Leg
                {
                    ScheduleId = s.Id, FlightNumber = s.Flight.FlightNumber, Aircraft = s.Flight.Aircraft.Model, Airline = s.Flight.Airline.Name,
                    OriginId = s.Flight.Route.OriginAirportId, DestId = s.Flight.Route.DestinationAirportId,
                    OriginIata = s.Flight.Route.OriginAirport.IataCode, DestIata = s.Flight.Route.DestinationAirport.IataCode,
                    OriginCity = s.Flight.Route.OriginAirport.City.Name, DestCity = s.Flight.Route.DestinationAirport.City.Name,
                    OriginTz = s.Flight.Route.OriginAirport.TimeZoneId, DestTz = s.Flight.Route.DestinationAirport.TimeZoneId,
                    DepUtc = s.DepartureUtc, ArrUtc = s.ArrivalUtc, DistanceKm = s.Flight.Route.DistanceKm, Status = s.Status,
                    Available = s.Inventory.Where(i => i.TravelClass == cls).Select(i => i.TotalSeats - i.BlockedSeats - i.SoldSeats).FirstOrDefault(),
                    BaseFare = s.Flight.Fares.Where(f => f.TravelClass == cls).Select(f => f.BaseFare).FirstOrDefault()
                });

        public string CancellationPolicyText()
        {
            var rules = _pricing.RefundRules;
            return string.Join(" · ", rules.Select(r => r.MinDaysBeforeDeparture == 0
                ? $"Under {rules.Where(x => x.MinDaysBeforeDeparture > 0).Min(x => x.MinDaysBeforeDeparture)} days: {r.RefundPercent}% refund"
                : $"{r.MinDaysBeforeDeparture}+ days before departure: {r.RefundPercent}% refund"));
        }

        public async Task<List<FlightOption>> SearchAsync(SearchRequest r, CancellationToken ct = default)
        {
            var now = DateTime.UtcNow;
            var originTz = (await _db.Airports.Where(a => r.OriginAirportIds.Contains(a.Id)).Select(a => a.TimeZoneId).FirstOrDefaultAsync(ct)) ?? "UTC";
            var fromUtc = TimeZoneHelper.ToUtc(r.FromLocalDate.Date, originTz);
            var toUtc = TimeZoneHelper.ToUtc(r.ToLocalDate.Date.AddDays(1), originTz);
            var windowEnd = toUtc.AddDays(4);   // room for up to two layovers
            int pax = r.Adults + r.Children + r.Seniors;

            // Single round-trip to the database for all candidate legs that still have enough seats.
            var legs = (await LegQuery(r.TravelClass)
                    .Where(l => l.DepUtc >= fromUtc && l.DepUtc < windowEnd && l.DepUtc > now)
                    .ToListAsync(ct))
                .Where(l => l.Available >= pax && l.BaseFare > 0).ToList();   // seat check done on class inventory

            var byOrigin = legs.ToLookup(l => l.OriginId);
            var dest = new HashSet<int>(r.DestinationAirportIds);
            var results = new List<List<Leg>>();

            void Dfs(List<Leg> path, HashSet<int> visited)
            {
                var last = path[^1];
                if (dest.Contains(last.DestId)) { results.Add(new List<Leg>(path)); return; }
                if (path.Count >= _o.MaxLegs || results.Count > 2000) return;
                foreach (var next in byOrigin[last.DestId])
                {
                    var layover = next.DepUtc - last.ArrUtc;
                    if (layover < TimeSpan.FromMinutes(_o.MinimumLayoverMinutes)) continue;   // minimum 90 minutes
                    if (layover > TimeSpan.FromMinutes(_o.MaximumLayoverMinutes)) continue;
                    if (visited.Contains(next.DestId)) continue;                                // no airport loops
                    path.Add(next); visited.Add(next.DestId);
                    Dfs(path, visited);
                    path.RemoveAt(path.Count - 1); visited.Remove(next.DestId);
                }
            }

            foreach (var first in legs.Where(l => r.OriginAirportIds.Contains(l.OriginId) && l.DepUtc >= fromUtc && l.DepUtc < toUtc))
                Dfs(new List<Leg> { first }, new HashSet<int> { first.OriginId, first.DestId });

            var options = results
                .Where(p => (p[^1].ArrUtc - p[0].DepUtc) <= TimeSpan.FromHours(36))
                .Select(p => ToOption(p, r.TravelClass, r.Adults, r.Children, r.Seniors, now)).ToList();

            return (r.Sort == "duration"
                    ? options.OrderBy(o => o.Duration).ThenBy(o => o.TotalPrice)
                    : options.OrderBy(o => o.TotalPrice).ThenBy(o => o.Duration))
                .Take(60).ToList();
        }

        private FlightOption ToOption(List<Leg> path, TravelClass cls, int adults, int children, int seniors, DateTime now)
        {
            var quote = _pricing.Quote(path.Select(p => p.BaseFare).ToList(), adults, children, seniors, path[0].DepUtc, now);
            return new FlightOption
            {
                Id = string.Join("-", path.Select(p => p.ScheduleId)),
                Segments = path.Select(ToSegment).ToList(),
                AvailableSeats = path.Min(p => p.Available),
                TravelClass = cls.ToString(),
                TotalPrice = quote.Total,
                PricePerAdult = Math.Round(path.Sum(p => p.BaseFare) * quote.Multiplier, 2),
                PriceTier = quote.TierLabel,
                CancellationPolicy = CancellationPolicyText()
            };
        }

        private static FlightSegment ToSegment(Leg l) => new()
        {
            ScheduleId = l.ScheduleId, FlightNumber = l.FlightNumber, FromIata = l.OriginIata, ToIata = l.DestIata,
            FromCity = l.OriginCity, ToCity = l.DestCity,
            DepartureUtc = l.DepUtc, ArrivalUtc = l.ArrUtc,
            Departure = TimeZoneHelper.ToLocal(l.DepUtc, l.OriginTz), Arrival = TimeZoneHelper.ToLocal(l.ArrUtc, l.DestTz),
            DepartureZone = TimeZoneHelper.OffsetLabel(l.DepUtc, l.OriginTz), ArrivalZone = TimeZoneHelper.OffsetLabel(l.ArrUtc, l.DestTz),
            Aircraft = l.Aircraft, Airline = l.Airline, Status = l.Status.ToString(), Available = l.Available, DistanceKm = l.DistanceKm
        };

        public async Task<(FlightOption? Option, string? Error)> BuildOptionAsync(string key, TravelClass cls, int adults, int children, int seniors, CancellationToken ct = default)
        {
            var ids = new List<int>();
            foreach (var part in (key ?? "").Split('-', StringSplitOptions.RemoveEmptyEntries))
            {
                if (!int.TryParse(part, out var id)) return (null, "The selected flight is not valid.");
                ids.Add(id);
            }
            if (ids.Count == 0 || ids.Count > _o.MaxLegs) return (null, "The selected itinerary is not valid.");

            var found = await LegQuery(cls).Where(l => ids.Contains(l.ScheduleId)).ToListAsync(ct);
            if (found.Count != ids.Count) return (null, "One of the selected flights is no longer available.");
            var path = ids.Select(id => found.First(f => f.ScheduleId == id)).ToList();

            var now = DateTime.UtcNow;
            if (path.Any(p => p.Status == FlightScheduleStatus.Cancelled)) return (null, "A selected flight has been cancelled.");
            if (path[0].DepUtc <= now) return (null, "The selected flight has already departed.");
            for (int i = 1; i < path.Count; i++)
            {
                if (path[i].OriginId != path[i - 1].DestId) return (null, "The selected flights do not connect at the same airport.");
                if (path[i].DepUtc - path[i - 1].ArrUtc < TimeSpan.FromMinutes(_o.MinimumLayoverMinutes))
                    return (null, $"A connection needs at least {_o.MinimumLayoverMinutes} minutes between flights.");
            }
            if (path.Any(p => p.BaseFare <= 0)) return (null, "No fare is published for this class on a selected flight.");
            return (ToOption(path, cls, adults, children, seniors, now), null);
        }

        public async Task<FlightOption?> LookupFlightAsync(string flightNumber, DateTime localDate, CancellationToken ct = default)
        {
            var fn = flightNumber.Trim().ToUpperInvariant();
            var lo = localDate.Date.AddDays(-1); var hi = localDate.Date.AddDays(2);
            var rows = await _db.FlightSchedules.AsNoTracking()
                .Where(s => s.Flight.FlightNumber == fn && s.DepartureUtc >= lo && s.DepartureUtc < hi)
                .Select(s => new
                {
                    s.Id, s.DepartureUtc, s.ArrivalUtc, s.OriginalDepartureUtc, s.OriginalArrivalUtc, s.Status,
                    Fn = s.Flight.FlightNumber, Aircraft = s.Flight.Aircraft.Model, Airline = s.Flight.Airline.Name,
                    OId = s.Flight.Route.OriginAirportId, DId = s.Flight.Route.DestinationAirportId,
                    OIata = s.Flight.Route.OriginAirport.IataCode, DIata = s.Flight.Route.DestinationAirport.IataCode,
                    OCity = s.Flight.Route.OriginAirport.City.Name, DCity = s.Flight.Route.DestinationAirport.City.Name,
                    OTz = s.Flight.Route.OriginAirport.TimeZoneId, DTz = s.Flight.Route.DestinationAirport.TimeZoneId,
                    Dist = s.Flight.Route.DistanceKm,
                    Inv = s.Inventory.Select(i => new { i.TravelClass, Avail = i.TotalSeats - i.BlockedSeats - i.SoldSeats }).ToList(),
                    Fares = s.Flight.Fares.Select(f => new { f.TravelClass, f.BaseFare }).ToList()
                }).ToListAsync(ct);

            // Match on the airport-LOCAL departure date.
            var row = rows.FirstOrDefault(x => TimeZoneHelper.ToLocal(x.DepartureUtc, x.OTz).Date == localDate.Date);
            if (row == null) return null;

            var seg = new FlightSegment
            {
                ScheduleId = row.Id, FlightNumber = row.Fn, FromIata = row.OIata, ToIata = row.DIata, FromCity = row.OCity, ToCity = row.DCity,
                DepartureUtc = row.DepartureUtc, ArrivalUtc = row.ArrivalUtc,
                Departure = TimeZoneHelper.ToLocal(row.DepartureUtc, row.OTz), Arrival = TimeZoneHelper.ToLocal(row.ArrivalUtc, row.DTz),
                DepartureZone = TimeZoneHelper.OffsetLabel(row.DepartureUtc, row.OTz), ArrivalZone = TimeZoneHelper.OffsetLabel(row.ArrivalUtc, row.DTz),
                Aircraft = row.Aircraft, Airline = row.Airline, Status = row.Status.ToString(), DistanceKm = row.Dist
            };
            var classes = Enum.GetValues<TravelClass>().Select(c => new ClassInfo
            {
                Name = c.ToString(),
                BaseFare = row.Fares.FirstOrDefault(f => f.TravelClass == c)?.BaseFare ?? 0,
                Available = row.Inv.FirstOrDefault(i => i.TravelClass == c)?.Avail ?? 0
            }).ToList();
            return new FlightOption
            {
                Id = row.Id.ToString(), Segments = { seg }, Classes = classes,
                AvailableSeats = classes.Sum(c => c.Available), CancellationPolicy = CancellationPolicyText(),
                TimingChanged = row.DepartureUtc != row.OriginalDepartureUtc || row.ArrivalUtc != row.OriginalArrivalUtc
            };
        }
    }
}
