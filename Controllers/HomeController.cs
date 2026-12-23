using System.Diagnostics;
using AeroFlow.Models;
using AeroFlow.Services;
using Microsoft.AspNetCore.Mvc;

namespace AeroFlow.Controllers
{
    /// <summary>Public pages: flight search, results, flight lookup. Guests may use all of these.</summary>
    public class HomeController : Controller
    {
        private readonly ICatalogService _catalog;
        private readonly ICityResolver _cities;
        private readonly IFlightSearchService _search;
        private readonly IWebHostEnvironment _env;

        public HomeController(ICatalogService catalog, ICityResolver cities, IFlightSearchService search, IWebHostEnvironment env)
        { _catalog = catalog; _cities = cities; _search = search; _env = env; }

        public async Task<IActionResult> Index()
        {
            var model = new FlightSearchViewModel { AirportList = await _catalog.AirportOptionsAsync() };
            ViewBag.Destinations = await _catalog.PopularDestinationsAsync(_env.WebRootPath);
            return View(model);
        }

        // POST: validate, then redirect to the (bookmarkable) Results URL.
        [HttpPost]
        public async Task<IActionResult> Search(FlightSearchViewModel model)
        {
            if (!ModelState.IsValid)
            {
                model.AirportList = await _catalog.AirportOptionsAsync();
                ViewBag.Destinations = await _catalog.PopularDestinationsAsync(_env.WebRootPath);
                return View("Index", model);
            }
            return RedirectToAction("Results", RouteValues(model));
        }

        private static object RouteValues(FlightSearchViewModel m) => new
        {
            origin = m.Origin, destination = m.Destination, originCityId = m.OriginCityId, destinationCityId = m.DestinationCityId,
            departureDate = m.DepartureDate?.ToString("yyyy-MM-dd"), departureDateTo = m.DepartureDateTo?.ToString("yyyy-MM-dd"),
            returnDate = m.ReturnDate?.ToString("yyyy-MM-dd"), returnDateTo = m.ReturnDateTo?.ToString("yyyy-MM-dd"),
            tripType = m.TripType, adults = m.Adults, children = m.Children, seniors = m.Seniors,
            travelClass = m.TravelClass, smokingPreference = m.SmokingPreference, sort = m.Sort
        };

        // GET: /Home/Results - city resolution, direct + connecting search, onward and return lists.
        [HttpGet]
        public async Task<IActionResult> Results(FlightSearchViewModel s)
        {
            s.AirportList = await _catalog.AirportOptionsAsync();
            if (!ModelState.IsValid)
            {
                ViewBag.Destinations = await _catalog.PopularDestinationsAsync(_env.WebRootPath);
                return View("Index", s);
            }

            var o = await _cities.ResolveAsync(s.Origin, s.OriginCityId);
            var d = await _cities.ResolveAsync(s.Destination, s.DestinationCityId);
            if (o.Status != ResolutionStatus.Resolved || d.Status != ResolutionStatus.Resolved)
                return View("ResolveCities", new CityResolutionViewModel { Search = s, Origin = o, Destination = d });

            var vm = new FlightResultsViewModel { Search = s, OriginLabel = o.City!.Qualified, DestinationLabel = d.City!.Qualified };
            if (o.City.Id == d.City.Id)
            {
                vm.HasError = true; vm.ErrorMessage = "Origin and destination are the same city. Choose a different destination.";
                return View(vm);
            }
            s.OriginCityId = o.City.Id; s.DestinationCityId = d.City.Id;

            var oa = await _cities.AirportIdsAsync(o.City.Id); var da = await _cities.AirportIdsAsync(d.City.Id);
            var cls = Enum.Parse<Domain.TravelClass>(s.TravelClass);
            var depTo = s.DepartureDateTo ?? s.DepartureDate!.Value;

            vm.OnwardFlights = await _search.SearchAsync(new SearchRequest(oa, da, s.DepartureDate!.Value, depTo, cls, s.Adults, s.Children, s.Seniors, s.Sort));
            if (s.IsRoundTrip)
                vm.ReturnFlights = await _search.SearchAsync(new SearchRequest(da, oa, s.ReturnDate!.Value, s.ReturnDateTo ?? s.ReturnDate.Value, cls, s.Adults, s.Children, s.Seniors, s.Sort));

            if (vm.OnwardFlights.Count > 0 && !vm.OnwardFlights.Any(f => f.IsDirect))
                vm.Notices.Add($"There is no direct service from {o.City.Qualified} to {d.City.Qualified} on these dates. Connecting itineraries (via transfer airports) are shown.");
            return View(vm);
        }

        // GET/POST: public flight lookup by number + date (PDF section 19).
        [HttpGet]
        public IActionResult FlightDetails() => View(new FlightLookupViewModel());

        [HttpPost]
        public async Task<IActionResult> FlightDetails(FlightLookupViewModel model)
        {
            model.Searched = true;
            if (ModelState.IsValid) model.Result = await _search.LookupFlightAsync(model.FlightNumber!, model.TravelDate!.Value);
            return View(model);
        }

        public IActionResult About() => View();
        public IActionResult Contact() => View(new ContactViewModel());

        [HttpPost]
        public IActionResult Contact(ContactViewModel model)
        {
            if (!ModelState.IsValid) return View(model);
            TempData["ContactSuccess"] = "Thanks! Our support team will get back to you within 24 hours.";
            return RedirectToAction("Contact");
        }

        public IActionResult Privacy() => View();

        [ResponseCache(Duration = 0, Location = ResponseCacheLocation.None, NoStore = true)]
        public IActionResult Error() => View(new ErrorViewModel { RequestId = Activity.Current?.Id ?? HttpContext.TraceIdentifier });
    }
}