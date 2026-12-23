using System.Text.RegularExpressions;
using AeroFlow.Data;
using AeroFlow.Domain;
using AeroFlow.Infrastructure;
using Microsoft.EntityFrameworkCore;

namespace AeroFlow.Services
{
    public enum ResolutionStatus { Resolved, Ambiguous, Unserviced, NotFound }

    public class CityCandidate
    {
        public int Id { get; set; }
        public string Qualified { get; set; } = "";
        public bool IsServiced { get; set; }
        public string Airports { get; set; } = "";
        public double? DistanceKm { get; set; }
    }

    public class CityResolution
    {
        public string Query { get; set; } = "";
        public ResolutionStatus Status { get; set; }
        /// <summary>The serviced city to search with (when Resolved).</summary>
        public CityCandidate? City { get; set; }
        /// <summary>All matching cities (when Ambiguous), or the unserviced city when Unserviced.</summary>
        public List<CityCandidate> Candidates { get; set; } = new();
        /// <summary>Nearest serviced city and its distance (when Unserviced).</summary>
        public CityCandidate? Nearest { get; set; }
    }

    public interface ICityResolver
    {
        Task<CityResolution> ResolveAsync(string? text, int? chosenCityId, CancellationToken ct = default);
        Task<List<int>> AirportIdsAsync(int cityId, CancellationToken ct = default);
    }

    /// <summary>
    /// Implements PDF section 9: text entry -> ambiguity check -> serviced check -> nearest serviced city.
    /// </summary>
    public class CityResolver : ICityResolver
    {
        private static readonly Regex Paren = new(@"\(([A-Za-z]{3})\)", RegexOptions.Compiled);
        private readonly ApplicationDbContext _db;
        public CityResolver(ApplicationDbContext db) => _db = db;

        public Task<List<int>> AirportIdsAsync(int cityId, CancellationToken ct = default) =>
            _db.Airports.Where(a => a.CityId == cityId && a.IsActive).Select(a => a.Id).ToListAsync(ct);

        public async Task<CityResolution> ResolveAsync(string? text, int? chosenCityId, CancellationToken ct = default)
        {
            var res = new CityResolution { Query = text ?? "" };

            var cities = await _db.Cities.AsNoTracking().Include(c => c.Airports).ToListAsync(ct);
            // A city is serviced when one of its active airports has an active route.
            var routeAirports = await _db.Routes.AsNoTracking().Where(r => r.IsActive)
                .Select(r => new { r.OriginAirportId, r.DestinationAirportId }).ToListAsync(ct);
            var serviced = new HashSet<int>(routeAirports.SelectMany(r => new[] { r.OriginAirportId, r.DestinationAirportId }));
            bool IsServiced(City c) => c.Airports.Any(a => a.IsActive && serviced.Contains(a.Id));
            CityCandidate Cand(City c) => new()
            {
                Id = c.Id, Qualified = c.Qualified, IsServiced = IsServiced(c),
                Airports = string.Join(", ", c.Airports.Select(a => a.IataCode))
            };

            List<City> matches;
            if (chosenCityId.HasValue)
            {
                matches = cities.Where(c => c.Id == chosenCityId.Value).ToList();
            }
            else
            {
                var q = (text ?? "").Trim();
                if (q.Length == 0) { res.Status = ResolutionStatus.NotFound; return res; }

                // 1) "(LHE)" or a bare 3-letter airport code
                string? code = Paren.Match(q) is { Success: true } m ? m.Groups[1].Value : (q.Length == 3 ? q : null);
                matches = new List<City>();
                if (code != null)
                    matches = cities.Where(c => c.Airports.Any(a => a.IataCode.Equals(code, StringComparison.OrdinalIgnoreCase))).ToList();

                // 2) City name (optionally "Name, qualifier")
                if (matches.Count == 0)
                {
                    var parts = q.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
                    var name = Paren.Replace(parts[0], "").Trim();
                    var qualifier = parts.Length > 1 ? string.Join(" ", parts.Skip(1)) : null;
                    matches = cities.Where(c => c.Name.Equals(name, StringComparison.OrdinalIgnoreCase)).ToList();
                    if (matches.Count == 0 && name.Length >= 3)
                        matches = cities.Where(c => c.Name.StartsWith(name, StringComparison.OrdinalIgnoreCase)).ToList();
                    if (matches.Count == 0 && name.Length >= 3)
                        matches = cities.Where(c => c.Airports.Any(a => a.Name.Contains(name, StringComparison.OrdinalIgnoreCase))).ToList();
                    if (qualifier != null && matches.Count > 1)
                    {
                        var narrowed = matches.Where(c => c.Qualified.Contains(qualifier, StringComparison.OrdinalIgnoreCase)).ToList();
                        if (narrowed.Count > 0) matches = narrowed;
                    }
                }
            }

            matches = matches.DistinctBy(c => c.Id).ToList();
            if (matches.Count == 0) { res.Status = ResolutionStatus.NotFound; return res; }

            if (matches.Count > 1)
            {
                // Show every matching city with extra qualification (region/country) so the user can choose.
                res.Status = ResolutionStatus.Ambiguous;
                res.Candidates = matches.Select(Cand).ToList();
                return res;
            }

            var city = matches[0];
            var cand = Cand(city);
            if (cand.IsServiced) { res.Status = ResolutionStatus.Resolved; res.City = cand; return res; }

            // Not serviced: suggest the nearest serviced city and the distance to it.
            res.Status = ResolutionStatus.Unserviced;
            res.Candidates = new List<CityCandidate> { cand };
            var nearest = cities.Where(IsServiced)
                .Select(c => new { City = c, Km = GeoMath.DistanceKm(city.Latitude, city.Longitude, c.Latitude, c.Longitude) })
                .OrderBy(x => x.Km).FirstOrDefault();
            if (nearest != null)
            {
                res.Nearest = Cand(nearest.City);
                res.Nearest.DistanceKm = Math.Round(nearest.Km);
            }
            return res;
        }
    }
}
