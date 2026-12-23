using AeroFlow.Data;
using AeroFlow.Domain;
using AeroFlow.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Route = AeroFlow.Domain.Route;

namespace AeroFlow.Services
{
    public interface IStaffAdminService
    {
        Task<ServiceResult<string>> AddCityAsync(string name, string country, string? region, double lat, double lon, string staff);
        Task<ServiceResult<string>> AddAirportAsync(string iata, string name, int cityId, double lat, double lon, string tz, string staff);
        Task<ServiceResult<string>> SetAirportActiveAsync(int id, bool active, string staff);
        Task<ServiceResult<string>> AddRouteAsync(int originId, int destId, string staff);
        Task<ServiceResult<string>> AddAirlineAsync(string code, string name, string staff);
        Task<ServiceResult<string>> AddAircraftAsync(string registration, string model, int airlineId, int first, int business, int club, string staff);
        Task<ServiceResult<string>> SetAircraftActiveAsync(int id, bool active, string staff);
        Task<ServiceResult<string>> AddFlightAsync(string flightNumber, int routeId, int airlineId, int aircraftId, TimeSpan localDeparture, int durationMinutes, decimal clubFare, decimal businessFare, decimal firstFare, string staff);
        Task<ServiceResult<string>> UpdateFareAsync(int flightId, decimal club, decimal business, decimal first, string staff);
        /// <summary>Changes one dated flight's times/status. Returns affected customer emails for notification.</summary>
        Task<ServiceResult<List<string>>> ChangeScheduleAsync(int scheduleId, DateTime newDepartureLocal, DateTime newArrivalLocal, FlightScheduleStatus status, string staff);
        Task LogAsync(string staffId, string staffName, string action, string? details);
    }

    /// <summary>Master-data maintenance for Admin/Clerk screens. Every change is written to the staff audit log.</summary>
    public class StaffAdminService : IStaffAdminService
    {
        private readonly ApplicationDbContext _db;
        private readonly IBookingQueryService _query;
        private readonly IScheduleGenerator _gen;
        public StaffAdminService(ApplicationDbContext db, IBookingQueryService query, IScheduleGenerator gen) { _db = db; _query = query; _gen = gen; }

        public async Task LogAsync(string staffId, string staffName, string action, string? details)
        {
            _db.StaffActionLogs.Add(new StaffActionLog { StaffUserId = staffId, StaffName = staffName, Action = action, Details = details });
            await _db.SaveChangesAsync();
        }
        private Task Audit(string staff, string action, string details) => LogAsync("", staff, action, details);
        private static ServiceResult<string> Ok(string m) => ServiceResult<string>.Ok(m);
        private static ServiceResult<string> Fail(string m) => ServiceResult<string>.Fail(m);

        public async Task<ServiceResult<string>> AddCityAsync(string name, string country, string? region, double lat, double lon, string staff)
        {
            if (string.IsNullOrWhiteSpace(name) || string.IsNullOrWhiteSpace(country)) return Fail("City name and country are required.");
            if (await _db.Cities.AnyAsync(c => c.Name == name && c.Country == country && c.Region == region)) return Fail("That city already exists.");
            _db.Cities.Add(new City { Name = name.Trim(), Country = country.Trim(), Region = string.IsNullOrWhiteSpace(region) ? null : region.Trim(), Latitude = lat, Longitude = lon });
            await _db.SaveChangesAsync(); await Audit(staff, "AddCity", name);
            return Ok($"City {name} added.");
        }

        public async Task<ServiceResult<string>> AddAirportAsync(string iata, string name, int cityId, double lat, double lon, string tz, string staff)
        {
            iata = (iata ?? "").Trim().ToUpperInvariant();
            if (iata.Length != 3) return Fail("IATA code must be exactly 3 letters.");
            if (await _db.Airports.AnyAsync(a => a.IataCode == iata)) return Fail("An airport with that code already exists.");
            if (!await _db.Cities.AnyAsync(c => c.Id == cityId)) return Fail("Choose a valid city.");
            try { TimeZoneHelper.Find(tz); } catch { return Fail("Unknown time-zone id (use an IANA id such as Asia/Karachi)."); }
            _db.Airports.Add(new Airport { IataCode = iata, Name = name.Trim(), CityId = cityId, Latitude = lat, Longitude = lon, TimeZoneId = tz });
            await _db.SaveChangesAsync(); await Audit(staff, "AddAirport", iata);
            return Ok($"Airport {iata} added.");
        }

        public async Task<ServiceResult<string>> SetAirportActiveAsync(int id, bool active, string staff)
        {
            var a = await _db.Airports.FindAsync(id); if (a == null) return Fail("Airport not found.");
            a.IsActive = active; await _db.SaveChangesAsync(); await Audit(staff, active ? "ActivateAirport" : "DeactivateAirport", a.IataCode);
            return Ok($"Airport {a.IataCode} {(active ? "activated" : "deactivated")}.");
        }

        public async Task<ServiceResult<string>> AddRouteAsync(int originId, int destId, string staff)
        {
            if (originId == destId) return Fail("Origin and destination must differ.");
            var o = await _db.Airports.FindAsync(originId); var d = await _db.Airports.FindAsync(destId);
            if (o == null || d == null) return Fail("Choose valid airports.");
            if (await _db.Routes.AnyAsync(r => r.OriginAirportId == originId && r.DestinationAirportId == destId)) return Fail("That route already exists.");
            _db.Routes.Add(new Route { OriginAirportId = originId, DestinationAirportId = destId,
                DistanceKm = Math.Round(GeoMath.DistanceKm(o.Latitude, o.Longitude, d.Latitude, d.Longitude)) });
            await _db.SaveChangesAsync(); await Audit(staff, "AddRoute", $"{o.IataCode}-{d.IataCode}");
            return Ok($"Route {o.IataCode} → {d.IataCode} added (distance calculated automatically).");
        }

        public async Task<ServiceResult<string>> AddAirlineAsync(string code, string name, string staff)
        {
            code = (code ?? "").Trim().ToUpperInvariant();
            if (code.Length != 2 || string.IsNullOrWhiteSpace(name)) return Fail("Airline code (2 letters) and name are required.");
            if (await _db.Airlines.AnyAsync(a => a.IataCode == code)) return Fail("That airline code exists.");
            _db.Airlines.Add(new Airline { IataCode = code, Name = name.Trim() });
            await _db.SaveChangesAsync(); await Audit(staff, "AddAirline", code);
            return Ok($"Airline {name} added.");
        }

        public async Task<ServiceResult<string>> AddAircraftAsync(string registration, string model, int airlineId, int first, int business, int club, string staff)
        {
            if (string.IsNullOrWhiteSpace(registration) || string.IsNullOrWhiteSpace(model)) return Fail("Registration and model are required.");
            if (first < 0 || business < 0 || club < 0 || first + business + club == 0) return Fail("Enter the seat counts per class.");
            if (await _db.Aircraft.AnyAsync(a => a.Registration == registration)) return Fail("That registration exists.");
            var ac = new Aircraft { Registration = registration.Trim(), Model = model.Trim(), AirlineId = airlineId };
            int row = 1;
            void Cabin(int count, TravelClass c, string[] letters)
            {
                for (int p = 0; p < count; p++) { ac.Seats.Add(new AircraftSeat { Row = row + p / letters.Length, Letter = letters[p % letters.Length], TravelClass = c }); }
                row += (int)Math.Ceiling(count / (double)letters.Length) + 1;
            }
            Cabin(first, TravelClass.First, new[] { "A", "C", "D", "F" });
            Cabin(business, TravelClass.Business, new[] { "A", "C", "D", "F" });
            Cabin(club, TravelClass.Club, new[] { "A", "B", "C", "D", "E", "F" });
            _db.Aircraft.Add(ac); await _db.SaveChangesAsync(); await Audit(staff, "AddAircraft", registration);
            return Ok($"Aircraft {registration} added with {first + business + club} seats.");
        }

        public async Task<ServiceResult<string>> SetAircraftActiveAsync(int id, bool active, string staff)
        {
            var a = await _db.Aircraft.FindAsync(id); if (a == null) return Fail("Aircraft not found.");
            a.IsActive = active; await _db.SaveChangesAsync(); await Audit(staff, "SetAircraftActive", $"{a.Registration}={active}");
            return Ok($"Aircraft {a.Registration} updated.");
        }

        public async Task<ServiceResult<string>> AddFlightAsync(string fn, int routeId, int airlineId, int aircraftId, TimeSpan dep, int minutes, decimal club, decimal biz, decimal first, string staff)
        {
            fn = (fn ?? "").Trim().ToUpperInvariant();
            if (fn.Length < 3) return Fail("Enter a flight number such as AF901.");
            if (await _db.Flights.AnyAsync(f => f.FlightNumber == fn)) return Fail("That flight number already exists.");
            if (minutes < 20 || minutes > 1200) return Fail("Duration must be between 20 and 1200 minutes.");
            if (club <= 0 || biz <= 0 || first <= 0) return Fail("All three fares must be greater than zero.");
            if (!await _db.Routes.AnyAsync(r => r.Id == routeId) || !await _db.Aircraft.AnyAsync(a => a.Id == aircraftId)) return Fail("Choose a valid route and aircraft.");
            var f = new Flight { FlightNumber = fn, RouteId = routeId, AirlineId = airlineId, AircraftId = aircraftId, LocalDepartureTime = dep, DurationMinutes = minutes };
            f.Fares.Add(new FlightFare { TravelClass = TravelClass.Club, BaseFare = club });
            f.Fares.Add(new FlightFare { TravelClass = TravelClass.Business, BaseFare = biz });
            f.Fares.Add(new FlightFare { TravelClass = TravelClass.First, BaseFare = first });
            _db.Flights.Add(f); await _db.SaveChangesAsync();
            int n = await _gen.EnsureHorizonAsync();     // dated schedules + seat inventory for the next 60 days
            await Audit(staff, "AddFlight", fn);
            return Ok($"Flight {fn} added and {n} dated schedules created.");
        }

        public async Task<ServiceResult<string>> UpdateFareAsync(int flightId, decimal club, decimal business, decimal first, string staff)
        {
            if (club <= 0 || business <= 0 || first <= 0) return Fail("Fares must be greater than zero.");
            var fares = await _db.FlightFares.Where(f => f.FlightId == flightId).ToListAsync();
            if (fares.Count == 0) return Fail("Flight not found.");
            foreach (var f in fares) f.BaseFare = f.TravelClass switch { TravelClass.Club => club, TravelClass.Business => business, _ => first };
            await _db.SaveChangesAsync(); await Audit(staff, "UpdateFare", $"flight {flightId}");
            return Ok("Fares updated. Existing bookings keep the price they were sold at.");
        }

        public async Task<ServiceResult<List<string>>> ChangeScheduleAsync(int scheduleId, DateTime depLocal, DateTime arrLocal, FlightScheduleStatus status, string staff)
        {
            var s = await _db.FlightSchedules.Include(x => x.Flight).ThenInclude(f => f.Route).ThenInclude(r => r.OriginAirport)
                .Include(x => x.Flight).ThenInclude(f => f.Route).ThenInclude(r => r.DestinationAirport).FirstOrDefaultAsync(x => x.Id == scheduleId);
            if (s == null) return ServiceResult<List<string>>.Fail("Flight schedule not found.");
            var r = s.Flight.Route;
            var depUtc = TimeZoneHelper.ToUtc(depLocal, r.OriginAirport.TimeZoneId);
            var arrUtc = TimeZoneHelper.ToUtc(arrLocal, r.DestinationAirport.TimeZoneId);
            if (arrUtc <= depUtc) return ServiceResult<List<string>>.Fail("Arrival must be after departure (check the local times).");
            bool changed = depUtc != s.DepartureUtc || arrUtc != s.ArrivalUtc || status != s.Status;
            s.DepartureUtc = depUtc; s.ArrivalUtc = arrUtc; s.Status = status;
            if (changed) s.TimingChangedUtc = DateTime.UtcNow;
            await _db.SaveChangesAsync();
            await Audit(staff, "ChangeSchedule", $"{s.Flight.FlightNumber} #{scheduleId} -> {depUtc:u} / {status}");
            var emails = changed ? await _query.AffectedEmailsAsync(scheduleId) : new List<string>();
            return ServiceResult<List<string>>.Ok(emails);
        }
    }
}
