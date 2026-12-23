using AeroFlow.Data;
using AeroFlow.Domain;
using AeroFlow.Models;
using Microsoft.EntityFrameworkCore;

namespace AeroFlow.Services
{
    public interface IDashboardService
    {
        Task<DashboardInsights> CustomerAsync(string userId, CancellationToken ct = default);
        Task<DashboardInsights> StaffAsync(CancellationToken ct = default);
    }

    /// <summary>Builds chart, KPI, map and weather data for the customer and staff dashboards (all from the database).</summary>
    public class DashboardService : IDashboardService
    {
        private readonly ApplicationDbContext _db;
        public DashboardService(ApplicationDbContext db) => _db = db;

        private static ChartData Series(IEnumerable<(string Label, decimal Value)> rows)
        {
            var c = new ChartData();
            foreach (var r in rows) { c.Labels.Add(r.Label); c.Values.Add(r.Value); }
            return c;
        }

        private async Task<List<WeatherSpot>> DefaultWeatherAsync(int take, CancellationToken ct) =>
            await _db.Airports.AsNoTracking().Where(a => a.IsActive).OrderBy(a => a.IataCode).Take(take)
                .Select(a => new WeatherSpot { Name = a.City.Name, Iata = a.IataCode, Lat = a.Latitude, Lon = a.Longitude }).ToListAsync(ct);

        // ------------------------------------------------------------------ customer
        public async Task<DashboardInsights> CustomerAsync(string userId, CancellationToken ct = default)
        {
            var now = DateTime.UtcNow;
            var vm = new DashboardInsights();

            var bookings = await _db.Bookings.AsNoTracking().Where(b => b.UserId == userId)
                .Select(b => new { b.Status, b.TotalAmount, b.CreatedUtc, b.ConfirmedUtc, b.TotalDistanceKm, b.FirstDepartureUtc }).ToListAsync(ct);
            var confirmed = bookings.Where(b => b.Status == BookingStatus.Confirmed).ToList();

            // Spend per month, last 6 months (simulated payments).
            var first = new DateTime(now.Year, now.Month, 1).AddMonths(-5);
            vm.Trend = Series(Enumerable.Range(0, 6).Select(i =>
            {
                var m = first.AddMonths(i);
                var sum = confirmed.Where(b => { var d = b.ConfirmedUtc ?? b.CreatedUtc; return d.Year == m.Year && d.Month == m.Month; }).Sum(b => b.TotalAmount);
                return (m.ToString("MMM yy"), sum);
            }));

            vm.Status = Series(bookings.GroupBy(b => b.Status.ToString()).Select(g => (g.Key, (decimal)g.Count())));

            var txns = await _db.SkyMilesTransactions.AsNoTracking().Where(t => t.UserId == userId).OrderBy(t => t.CreatedUtc)
                .Select(t => new { t.CreatedUtc, t.BalanceAfter }).ToListAsync(ct);
            vm.Line = txns.Count == 0 ? Series(new[] { ("Start", 0m) }) : Series(txns.Select(t => (t.CreatedUtc.ToString("dd MMM"), (decimal)t.BalanceAfter)));

            var dests = await _db.BookingSegments.AsNoTracking()
                .Where(s => s.Booking.UserId == userId && s.IsActive && s.Booking.Status == BookingStatus.Confirmed)
                .Select(s => new { City = s.FlightSchedule.Flight.Route.DestinationAirport.City.Name, Country = s.FlightSchedule.Flight.Route.DestinationAirport.City.Country }).ToListAsync(ct);
            vm.Routes = Series(dests.GroupBy(d => d.City).OrderByDescending(g => g.Count()).Take(5).Select(g => (g.Key, (decimal)g.Count())));

            // Upcoming legs: map + weather.
            var up = await _db.BookingSegments.AsNoTracking()
                .Where(s => s.Booking.UserId == userId && s.IsActive && (s.Booking.Status == BookingStatus.Confirmed || s.Booking.Status == BookingStatus.Blocked) && s.FlightSchedule.DepartureUtc > now)
                .OrderBy(s => s.FlightSchedule.DepartureUtc).Take(12)
                .Select(s => new
                {
                    OI = s.FlightSchedule.Flight.Route.OriginAirport.IataCode, OC = s.FlightSchedule.Flight.Route.OriginAirport.City.Name,
                    OLat = s.FlightSchedule.Flight.Route.OriginAirport.Latitude, OLon = s.FlightSchedule.Flight.Route.OriginAirport.Longitude,
                    DI = s.FlightSchedule.Flight.Route.DestinationAirport.IataCode, DC = s.FlightSchedule.Flight.Route.DestinationAirport.City.Name,
                    DLat = s.FlightSchedule.Flight.Route.DestinationAirport.Latitude, DLon = s.FlightSchedule.Flight.Route.DestinationAirport.Longitude
                }).ToListAsync(ct);

            foreach (var u in up)
            {
                if (vm.Points.All(p => p.Iata != u.OI)) vm.Points.Add(new MapPoint { Iata = u.OI, City = u.OC, Lat = u.OLat, Lon = u.OLon, Kind = "origin" });
                if (vm.Points.All(p => p.Iata != u.DI)) vm.Points.Add(new MapPoint { Iata = u.DI, City = u.DC, Lat = u.DLat, Lon = u.DLon, Kind = "destination" });
                vm.Lines.Add(new MapLine { From = u.OI, To = u.DI });
            }
            if (up.Count > 0)
            {
                var f = up[0];
                vm.Weather.Add(new WeatherSpot { Name = f.OC, Iata = f.OI, Lat = f.OLat, Lon = f.OLon });
                vm.Weather.Add(new WeatherSpot { Name = f.DC, Iata = f.DI, Lat = f.DLat, Lon = f.DLon });
            }
            else
            {
                // No trips yet: show the network instead so the widgets are never empty.
                vm.Weather = await DefaultWeatherAsync(3, ct);
                var net = await _db.Airports.AsNoTracking().Where(a => a.IsActive).Select(a => new MapPoint { Iata = a.IataCode, City = a.City.Name, Lat = a.Latitude, Lon = a.Longitude, Kind = "hub" }).ToListAsync(ct);
                vm.Points = net;
            }

            vm.Kpis = new List<KpiItem>
            {
                new() { Label = "Total spent", Value = $"${confirmed.Sum(b => b.TotalAmount):N0}", Hint = "confirmed tickets (simulated)", Icon = "bi-wallet2" },
                new() { Label = "Distance booked", Value = $"{confirmed.Sum(b => b.TotalDistanceKm):N0} km", Hint = "across confirmed trips", Icon = "bi-globe-europe-africa" },
                new() { Label = "Trips completed", Value = confirmed.Count(b => b.FirstDepartureUtc < now).ToString(), Hint = "already flown", Icon = "bi-check2-circle" },
                new() { Label = "Countries", Value = dests.Select(d => d.Country).Distinct().Count().ToString(), Hint = "visited / booked", Icon = "bi-flag" }
            };
            return vm;
        }

        // ------------------------------------------------------------------ staff
        public async Task<DashboardInsights> StaffAsync(CancellationToken ct = default)
        {
            var now = DateTime.UtcNow; var today = now.Date;
            var since = today.AddDays(-13);
            var vm = new DashboardInsights();
            var days = Enumerable.Range(0, 14).Select(i => since.AddDays(i)).ToList();

            var created = await _db.Bookings.AsNoTracking().Where(b => b.CreatedUtc >= since).Select(b => b.CreatedUtc).ToListAsync(ct);
            vm.Trend = Series(days.Select(d => (d.ToString("dd MMM"), (decimal)created.Count(c => c.Date == d))));

            var paid = await _db.PaymentTransactions.AsNoTracking().Where(p => p.Status == PaymentStatus.Succeeded && p.CreatedUtc >= since).Select(p => new { p.CreatedUtc, p.Amount }).ToListAsync(ct);
            var refunded = await _db.RefundTransactions.AsNoTracking().Where(p => p.Status == RefundStatus.Succeeded && p.CreatedUtc >= since).Select(p => new { p.CreatedUtc, p.Amount }).ToListAsync(ct);
            vm.Revenue = Series(days.Select(d => (d.ToString("dd MMM"), paid.Where(p => p.CreatedUtc.Date == d).Sum(p => p.Amount) - refunded.Where(p => p.CreatedUtc.Date == d).Sum(p => p.Amount))));

            var all = await _db.Bookings.AsNoTracking().Select(b => new { b.Status, b.TravelClass, b.TotalAmount, b.BlockExpiresUtc }).ToListAsync(ct);
            vm.Status = Series(all.GroupBy(b => b.Status.ToString()).Select(g => (g.Key, (decimal)g.Count())));
            vm.Classes = Series(all.GroupBy(b => b.TravelClass.ToString()).Select(g => (g.Key, (decimal)g.Count())));

            var segs = await _db.BookingSegments.AsNoTracking().Where(s => s.IsActive && (s.Booking.Status == BookingStatus.Confirmed || s.Booking.Status == BookingStatus.Blocked))
                .Select(s => new { O = s.FlightSchedule.Flight.Route.OriginAirport.IataCode, D = s.FlightSchedule.Flight.Route.DestinationAirport.IataCode }).Take(5000).ToListAsync(ct);
            vm.Routes = Series(segs.GroupBy(s => $"{s.O}→{s.D}").OrderByDescending(g => g.Count()).Take(6).Select(g => (g.Key, (decimal)g.Count())));

            // Seat load factor for the next 7 days.
            var next7 = today.AddDays(7);
            var flights = await _db.FlightSchedules.AsNoTracking().Where(s => s.DepartureUtc >= today && s.DepartureUtc < next7 && s.Status != FlightScheduleStatus.Cancelled)
                .Select(s => new { s.DepartureUtc, Held = s.Inventory.Sum(i => i.SoldSeats + i.BlockedSeats), Total = s.Inventory.Sum(i => i.TotalSeats) }).ToListAsync(ct);
            vm.Line = Series(Enumerable.Range(0, 7).Select(i =>
            {
                var d = today.AddDays(i); var f = flights.Where(x => x.DepartureUtc.Date == d).ToList();
                int tot = f.Sum(x => x.Total);
                return (d.ToString("ddd dd"), tot == 0 ? 0m : Math.Round(100m * f.Sum(x => x.Held) / tot, 1));
            }));

            // Map of the whole network + weather at every airport.
            var airports = await _db.Airports.AsNoTracking().Where(a => a.IsActive)
                .Select(a => new { a.IataCode, City = a.City.Name, a.Latitude, a.Longitude }).ToListAsync(ct);
            vm.Points = airports.Select(a => new MapPoint { Iata = a.IataCode, City = a.City, Lat = a.Latitude, Lon = a.Longitude, Kind = "hub" }).ToList();
            vm.Weather = airports.Select(a => new WeatherSpot { Name = a.City, Iata = a.IataCode, Lat = a.Latitude, Lon = a.Longitude }).ToList();
            var routes = await _db.Routes.AsNoTracking().Where(r => r.IsActive)
                .Select(r => new { O = r.OriginAirport.IataCode, D = r.DestinationAirport.IataCode }).ToListAsync(ct);
            vm.Lines = routes.Where(r => string.CompareOrdinal(r.O, r.D) < 0).Select(r => new MapLine { From = r.O, To = r.D }).ToList();

            int total = all.Count;
            var conf = all.Where(b => b.Status == BookingStatus.Confirmed).ToList();
            int totalSeats = flights.Sum(f => f.Total);
            vm.Kpis = new List<KpiItem>
            {
                new() { Label = "Seat load (7 days)", Value = totalSeats == 0 ? "0%" : $"{100.0 * flights.Sum(f => f.Held) / totalSeats:0.#}%", Hint = "sold + blocked seats", Icon = "bi-people" },
                new() { Label = "Avg booking value", Value = conf.Count == 0 ? "$0" : $"${conf.Average(b => b.TotalAmount):N0}", Hint = "confirmed tickets", Icon = "bi-cash-coin" },
                new() { Label = "Cancellation rate", Value = total == 0 ? "0%" : $"{100.0 * all.Count(b => b.Status == BookingStatus.Cancelled) / total:0.#}%", Hint = "all bookings", Icon = "bi-x-octagon" },
                new() { Label = "Blocks expiring ≤ 48 h", Value = all.Count(b => b.Status == BookingStatus.Blocked && b.BlockExpiresUtc != null && b.BlockExpiresUtc <= now.AddHours(48)).ToString(), Hint = "seats about to be released", Icon = "bi-hourglass-split" },
                new() { Label = "Customers", Value = (await _db.Users.CountAsync(ct)).ToString("N0"), Hint = "registered accounts", Icon = "bi-person-check" }
            };
            return vm;
        }
    }
}
