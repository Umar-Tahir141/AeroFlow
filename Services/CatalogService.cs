using AeroFlow.Data;
using AeroFlow.Domain;
using AeroFlow.Models;
using Microsoft.EntityFrameworkCore;

namespace AeroFlow.Services
{
    public interface ICatalogService
    {
        Task<List<AirportOption>> AirportOptionsAsync(CancellationToken ct = default);
        Task<List<DestinationCard>> PopularDestinationsAsync(string webRoot, CancellationToken ct = default);
    }

    /// <summary>Reference data for the search form and the home page (all from the database).</summary>
    public class CatalogService : ICatalogService
    {
        private readonly ApplicationDbContext _db;
        public CatalogService(ApplicationDbContext db) => _db = db;

        public Task<List<AirportOption>> AirportOptionsAsync(CancellationToken ct = default) =>
            _db.Airports.AsNoTracking().Where(a => a.IsActive).OrderBy(a => a.City.Name)
               .Select(a => new AirportOption { Iata = a.IataCode, City = a.City.Name, Name = a.Name }).ToListAsync(ct);

        public async Task<List<DestinationCard>> PopularDestinationsAsync(string webRoot, CancellationToken ct = default)
        {
            // Lowest Club fare into each serviced airport; photo is used only when a matching file exists.
            var rows = await _db.Flights.AsNoTracking().Where(f => f.IsActive)
                .Select(f => new { f.Route.DestinationAirport.IataCode, City = f.Route.DestinationAirport.City.Name,
                    Fare = f.Fares.Where(x => x.TravelClass == TravelClass.Club).Select(x => x.BaseFare).FirstOrDefault() }).ToListAsync(ct);
            return rows.Where(r => r.Fare > 0).GroupBy(r => new { r.IataCode, r.City })
                .Select(g =>
                {
                    var img = $"{g.Key.City.ToLowerInvariant()}.jpg";
                    bool has = File.Exists(Path.Combine(webRoot, "images", "destinations", img));
                    return new DestinationCard { City = g.Key.City, Iata = g.Key.IataCode, FromPrice = g.Min(x => x.Fare),
                        Tagline = "Fly with AeroFlow", ImageFile = has ? img : "" };
                })
                .OrderByDescending(d => d.ImageFile != "").ThenBy(d => d.City).Take(4).ToList();
        }
    }
}
