using AeroFlow.Domain;
using AeroFlow.Infrastructure;
using AeroFlow.Options;
using AeroFlow.Services;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Route = AeroFlow.Domain.Route;

namespace AeroFlow.Data
{
    /// <summary>
    /// Idempotent seeding of roles, demo accounts and the fictional airline network (no external APIs).
    /// Every block checks for existing rows by a natural key, so running twice changes nothing.
    /// </summary>
    public static class DbInitializer
    {
        private record AirportSeed(string Iata, string AirportName, string City, string Country, double CityLat, double CityLon,
            double Lat, double Lon, string Tz);
        private record CitySeed(string Name, string Country, string? Region, double Lat, double Lon);
        private record RouteSpec(string A, string B, string Model, string AirlineCode, string[] TimesAtoB, string[] TimesBtoA, int Days = 127);

        private static readonly AirportSeed[] Airports =
        {
            new("LHE","Allama Iqbal International Airport","Lahore","Pakistan",31.5497,74.3436,31.5216,74.4036,"Asia/Karachi"),
            new("KHI","Jinnah International Airport","Karachi","Pakistan",24.8607,67.0011,24.9065,67.1608,"Asia/Karachi"),
            new("ISB","Islamabad International Airport","Islamabad","Pakistan",33.6844,73.0479,33.5607,72.8495,"Asia/Karachi"),
            new("DXB","Dubai International Airport","Dubai","UAE",25.2048,55.2708,25.2532,55.3657,"Asia/Dubai"),
            new("DOH","Hamad International Airport","Doha","Qatar",25.2854,51.5310,25.2731,51.6081,"Asia/Qatar"),
            new("IST","Istanbul Airport","Istanbul","Türkiye",41.0082,28.9784,41.2753,28.7519,"Europe/Istanbul"),
            new("LHR","Heathrow Airport","London","UK",51.5074,-0.1278,51.4700,-0.4543,"Europe/London"),
            new("JED","King Abdulaziz International Airport","Jeddah","Saudi Arabia",21.4858,39.1925,21.6796,39.1565,"Asia/Riyadh"),
        };

        // Cities without an airport: they demonstrate "nearest serviced city" and ambiguous-name handling.
        private static readonly CitySeed[] UnservicedCities =
        {
            new("Rawalpindi","Pakistan","Punjab",33.5651,73.0169), new("Faisalabad","Pakistan","Punjab",31.4504,73.1350),
            new("Multan","Pakistan","Punjab",30.1575,71.5249),      new("Peshawar","Pakistan","Khyber Pakhtunkhwa",34.0151,71.5249),
            new("Sharjah","UAE",null,25.3463,55.4209),              new("Makkah","Saudi Arabia",null,21.3891,39.8579),
            new("Ankara","Türkiye",null,39.9334,32.8597),           new("Manchester","UK",null,53.4808,-2.2426),
            new("London","Canada","Ontario",42.9849,-81.2453),      // same name as London, UK -> ambiguity demo
        };

        // Recurring flights. Local departure times are at the origin airport of each direction.
        private static readonly RouteSpec[] Specs =
        {
            new("LHE","DXB","Airbus A320","AF", new[]{"08:00","19:30"}, new[]{"02:30","14:00"}),
            new("KHI","DXB","Airbus A320","AF", new[]{"06:30","17:45"}, new[]{"01:15","12:20"}),
            new("ISB","DXB","Boeing 787-9","AF",new[]{"09:15"},          new[]{"03:40","21:00"}),
            new("LHE","DOH","Airbus A320","GM", new[]{"10:30"},          new[]{"04:15","20:10"}),
            new("KHI","DOH","Airbus A320","GM", new[]{"07:10","22:00"},  new[]{"03:30"}),
            new("ISB","DOH","Airbus A320","GM", new[]{"11:45"},          new[]{"05:00"}),
            new("DXB","LHR","Airbus A350-900","AF", new[]{"08:40","14:30"}, new[]{"10:15","21:45"}),
            new("DOH","LHR","Boeing 787-9","GM", new[]{"07:50","15:20"}, new[]{"09:30","20:40"}),
            new("DXB","IST","Airbus A350-900","AF", new[]{"09:30"},      new[]{"12:45"}),
            new("DOH","IST","Airbus A320","AS", new[]{"13:10"},         new[]{"16:30"}),
            new("IST","LHR","Airbus A320","AS", new[]{"06:45","12:15","18:30"}, new[]{"08:20","13:40","19:50"}),
            new("KHI","JED","Boeing 787-9","CR", new[]{"05:20"},        new[]{"15:30"}),
            new("LHE","JED","Boeing 787-9","CR", new[]{"13:00"},        new[]{"23:15"}, 85),
            new("ISB","JED","Airbus A320","CR", new[]{"16:40"},         new[]{"01:50"}),
            new("JED","DXB","Airbus A320","CR", new[]{"09:00"},         new[]{"18:10"}),
            new("JED","DOH","Airbus A320","GM", new[]{"11:30"},         new[]{"14:50"}),
            new("JED","IST","Airbus A320","AS", new[]{"08:10"},         new[]{"17:40"}),
            new("LHE","KHI","Airbus A320","AF", new[]{"06:00","13:15","20:45"}, new[]{"07:30","15:00","22:10"}),
            new("KHI","ISB","Airbus A320","AF", new[]{"08:30","18:00"}, new[]{"10:30","20:15"}),
            new("LHE","ISB","Airbus A320","AF", new[]{"12:30"},         new[]{"14:00"}),
            new("ISB","LHR","Airbus A350-900","AF", new[]{"02:10"},     new[]{"12:40"}),
            new("LHE","LHR","Boeing 787-9","AF",new[]{"03:20"},         new[]{"13:30"}),
            new("LHE","IST","Airbus A350-900","AS", new[]{"04:40"},     new[]{"14:50"}, 85),
            new("ISB","IST","Boeing 787-9","AS",new[]{"22:20"},         new[]{"09:45"}),
        };

        public static async Task InitializeAsync(IServiceProvider sp, CancellationToken ct = default)
        {
            var db = sp.GetRequiredService<ApplicationDbContext>();
            var log = sp.GetRequiredService<ILoggerFactory>().CreateLogger("DbInitializer");
            await db.Database.MigrateAsync(ct);   // applies migrations created with 'dotnet ef migrations add'

            await SeedIdentityAsync(sp, db, ct);
            await SeedNetworkAsync(db, ct);
            await sp.GetRequiredService<IConfigurationService>().LoadAsync(ct);   // admin-edited policies/settings override appsettings
            int n = await sp.GetRequiredService<IScheduleGenerator>().EnsureHorizonAsync(ct);
            log.LogInformation("Seed finished. {Count} new flight schedules created.", n);
        }

        // ---------------- identity ----------------
        private static async Task SeedIdentityAsync(IServiceProvider sp, ApplicationDbContext db, CancellationToken ct)
        {
            var roles = sp.GetRequiredService<RoleManager<IdentityRole>>();
            var users = sp.GetRequiredService<UserManager<ApplicationUser>>();
            var cards = sp.GetRequiredService<ICardProtector>();
            var o = sp.GetRequiredService<IOptions<SeedOptions>>().Value;

            foreach (var r in new[] { Roles.Customer, Roles.Clerk, Roles.Admin })
                if (!await roles.RoleExistsAsync(r)) await roles.CreateAsync(new IdentityRole(r));

            // Creates the account if missing; on every start it re-asserts "verified, unlocked, correct password and roles"
            // so the two demo accounts always work. The password hash is set directly (bypasses the registration password rules).
         async Task Ensure(
    string userName,
    string email,
    string password,
    string first,
    string last,
    string[] wantedRoles,
    bool card)
{
    var u = await users.FindByEmailAsync(email);

    // Support upgrading an existing installation from .local to .com.
    if (u == null)
        u = await users.FindByNameAsync(userName);

    // Never silently overwrite a different account.
    var emailOwner = await users.FindByEmailAsync(email);
    if (emailOwner != null && u != null && emailOwner.Id != u.Id)
        throw new InvalidOperationException(
            $"The email {email} already belongs to another account.");

    bool isNew = u == null;

    if (isNew)
    {
        string? enc = null;
        string? last4 = null;

        if (card)
            (enc, last4) = cards.Protect("4242 4242 4242 4242");

        u = new ApplicationUser
        {
            UserName = userName,
            Email = email,
            FirstName = first,
            LastName = last,
            Address = "Demo address, Islamabad",
            Sex = "Other",
            Age = 30,
            PhoneNumber = "+92 300 0000000",
            EncryptedCardNumber = enc,
            CardLast4 = last4,
            SkyMiles = 0
        };
    }

    u!.UserName = userName;
    u.Email = email;
    u.EmailConfirmed = true;
    u.LockoutEnabled = true;
    u.LockoutEnd = null;
    u.AccessFailedCount = 0;
    u.PasswordHash = users.PasswordHasher.HashPassword(u, password);

    var result = isNew
        ? await users.CreateAsync(u)
        : await users.UpdateAsync(u);

    if (!result.Succeeded)
    {
        var errors = string.Join("; ", result.Errors.Select(e => e.Description));
        throw new InvalidOperationException(
            $"Admin account seeding failed: {errors}");
    }

    foreach (var role in wantedRoles)
    {
        if (!await users.IsInRoleAsync(u, role))
        {
            var roleResult = await users.AddToRoleAsync(u, role);

            if (!roleResult.Succeeded)
            {
                var errors = string.Join("; ",
                    roleResult.Errors.Select(e => e.Description));

                throw new InvalidOperationException(
                    $"Could not assign role {role}: {errors}");
            }
        }
    }
}

// The only automatically seeded account.
await Ensure(
    "admin",
    o.AdminEmail,
    o.AdminPassword,
    "System",
    "Admin",
    new[] { Roles.Admin },
    false);
        }

        // ---------------- airline network ----------------
        private static async Task SeedNetworkAsync(ApplicationDbContext db, CancellationToken ct)
        {
            // Cities + airports
            foreach (var a in Airports)
            {
                var city = await db.Cities.FirstOrDefaultAsync(c => c.Name == a.City && c.Country == a.Country, ct);
                if (city == null) { city = new City { Name = a.City, Country = a.Country, Latitude = a.CityLat, Longitude = a.CityLon }; db.Cities.Add(city); }
                if (!await db.Airports.AnyAsync(x => x.IataCode == a.Iata, ct))
                    db.Airports.Add(new Airport { IataCode = a.Iata, Name = a.AirportName, City = city, Latitude = a.Lat, Longitude = a.Lon, TimeZoneId = a.Tz });
            }
            foreach (var c in UnservicedCities)
                if (!await db.Cities.AnyAsync(x => x.Name == c.Name && x.Country == c.Country, ct))
                    db.Cities.Add(new City { Name = c.Name, Country = c.Country, Region = c.Region, Latitude = c.Lat, Longitude = c.Lon });
            await db.SaveChangesAsync(ct);

            // The UK city must be distinguishable from London, Canada.
            var ukLondon = await db.Cities.FirstOrDefaultAsync(c => c.Name == "London" && c.Country == "UK", ct);
            if (ukLondon != null && ukLondon.Region == null) { ukLondon.Region = "England"; await db.SaveChangesAsync(ct); }

            // Airlines
            var airlines = new[] { ("AF", "AeroFlow Airways"), ("GM", "Gulf Meridian"), ("AS", "Anatolia Skies"), ("CR", "Crescent Air") };
            foreach (var (code, name) in airlines)
                if (!await db.Airlines.AnyAsync(a => a.IataCode == code, ct)) db.Airlines.Add(new Airline { IataCode = code, Name = name });
            await db.SaveChangesAsync(ct);

            // Aircraft (fictional registrations) with physical seats
            var fleet = new (string Reg, string Model, string Airline)[]
            {
                ("AF-A350-01","Airbus A350-900","AF"), ("AF-A350-02","Airbus A350-900","AF"),
                ("AF-B787-01","Boeing 787-9","AF"),    ("AF-B787-02","Boeing 787-9","GM"),
                ("AF-A320-01","Airbus A320","AF"),     ("AF-A320-02","Airbus A320","GM"),
                ("AF-A320-03","Airbus A320","AS"),     ("AF-A320-04","Airbus A320","CR"),
            };
            foreach (var f in fleet)
            {
                if (await db.Aircraft.AnyAsync(a => a.Registration == f.Reg, ct)) continue;
                var airline = await db.Airlines.FirstAsync(a => a.IataCode == f.Airline, ct);
                var ac = new Aircraft { Registration = f.Reg, Model = f.Model, Airline = airline };
                BuildSeats(ac);
                db.Aircraft.Add(ac);
            }
            await db.SaveChangesAsync(ct);

            // Routes + flights + fares
            var airportByIata = await db.Airports.ToDictionaryAsync(a => a.IataCode, ct);
            var airlineByCode = await db.Airlines.ToDictionaryAsync(a => a.IataCode, ct);
            int fnCounter = 100;
            foreach (var s in Specs)
            {
                var a = airportByIata[s.A]; var b = airportByIata[s.B];
                double km = Math.Round(GeoMath.DistanceKm(a.Latitude, a.Longitude, b.Latitude, b.Longitude));
                var aircraftList = await db.Aircraft.Where(x => x.Model == s.Model && x.Airline.IataCode == s.AirlineCode).ToListAsync(ct);
                var aircraft = aircraftList.FirstOrDefault() ?? await db.Aircraft.FirstAsync(x => x.Model == s.Model, ct);

                foreach (var (src, dst, times) in new[] { (a, b, s.TimesAtoB), (b, a, s.TimesBtoA) })
                {
                    var route = await db.Routes.FirstOrDefaultAsync(r => r.OriginAirportId == src.Id && r.DestinationAirportId == dst.Id, ct);
                    if (route == null) { route = new Route { OriginAirport = src, DestinationAirport = dst, DistanceKm = km }; db.Routes.Add(route); }
                    foreach (var t in times)
                    {
                        string fn = $"{s.AirlineCode}{++fnCounter}";          // deterministic numbering keeps re-runs idempotent
                        if (await db.Flights.AnyAsync(f => f.FlightNumber == fn, ct)) continue;
                        int minutes = (int)(Math.Round((km / 800.0 * 60 + 35) / 5) * 5);   // cruise speed + taxi/climb allowance
                        var flight = new Flight
                        {
                            FlightNumber = fn, Route = route, Airline = airlineByCode[s.AirlineCode], Aircraft = aircraft,
                            LocalDepartureTime = TimeSpan.Parse(t), DurationMinutes = minutes, OperatingDays = s.Days
                        };
                        decimal club = Math.Round((decimal)(35 + 0.085 * km) / 5) * 5;
                        if (s.AirlineCode == "GM") club = Math.Round(club * 0.95m / 5) * 5;
                        flight.Fares.Add(new FlightFare { TravelClass = TravelClass.Club, BaseFare = club });
                        flight.Fares.Add(new FlightFare { TravelClass = TravelClass.Business, BaseFare = Math.Round(club * 2.1m / 5) * 5 });
                        flight.Fares.Add(new FlightFare { TravelClass = TravelClass.First, BaseFare = Math.Round(club * 3.4m / 5) * 5 });
                        db.Flights.Add(flight);
                    }
                }
                await db.SaveChangesAsync(ct);
            }
        }

        /// <summary>Cabin layouts by model. The last Club rows are the (fictional) smoking section.</summary>
        private static void BuildSeats(Aircraft ac)
        {
            (int first, int biz, int club) = ac.Model switch
            {
                "Airbus A350-900" => (8, 24, 90),
                "Boeing 787-9" => (6, 20, 84),
                _ => (4, 12, 120)
            };
            int row = 1;
            void Cabin(int count, TravelClass cls, string[] letters, int smokingRows = 0)
            {
                int placed = 0, cabinStart = row;
                int totalRows = (int)Math.Ceiling(count / (double)letters.Length);
                while (placed < count)
                {
                    foreach (var l in letters)
                    {
                        if (placed >= count) break;
                        ac.Seats.Add(new AircraftSeat { Row = row, Letter = l, TravelClass = cls, IsSmokingSection = smokingRows > 0 && row >= cabinStart + totalRows - smokingRows });
                        placed++;
                    }
                    row++;
                }
                row++;   // exit row gap between cabins
            }
            Cabin(first, TravelClass.First, new[] { "A", "C", "D", "F" });
            Cabin(biz, TravelClass.Business, new[] { "A", "C", "D", "F" });
            Cabin(club, TravelClass.Club, new[] { "A", "B", "C", "D", "E", "F" }, smokingRows: 2);
        }
    }
}
