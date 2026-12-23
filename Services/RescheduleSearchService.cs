using AeroFlow.Domain;
using AeroFlow.Models;

namespace AeroFlow.Services
{
    public interface IRescheduleSearchService
    {
        /// <summary>Runs the normal availability search for the new dates and estimates the fare difference.</summary>
        Task<RescheduleSearchViewModel> BuildAsync(BookingDetailsViewModel booking, DateTime newDate, DateTime? newReturn, CancellationToken ct = default);
    }

    /// <summary>Shared by the customer site and the staff desk (same business rules, one implementation).</summary>
    public class RescheduleSearchService : IRescheduleSearchService
    {
        private readonly ICityResolver _cities;
        private readonly IFlightSearchService _search;
        public RescheduleSearchService(ICityResolver cities, IFlightSearchService search) { _cities = cities; _search = search; }

        public async Task<RescheduleSearchViewModel> BuildAsync(BookingDetailsViewModel d, DateTime newDate, DateTime? newReturn, CancellationToken ct = default)
        {
            var vm = new RescheduleSearchViewModel { Booking = d, NewDepartureDate = newDate, NewReturnDate = newReturn };
            if (newDate.Date < DateTime.Today || (d.IsRoundTrip && (!newReturn.HasValue || newReturn.Value.Date < newDate.Date)))
            { vm.ErrorMessage = "Choose valid dates: not in the past, and the return cannot be earlier than the departure."; return vm; }

            var o = await _cities.ResolveAsync(d.OriginIata, null, ct);
            var de = await _cities.ResolveAsync(d.DestinationIata, null, ct);
            if (o.City == null || de.City == null) { vm.ErrorMessage = "Could not resolve the ticket's cities."; return vm; }
            var oa = await _cities.AirportIdsAsync(o.City.Id, ct); var da = await _cities.AirportIdsAsync(de.City.Id, ct);

            int a = d.Passengers.Count(p => p.EndsWith("(Adult)")), c = d.Passengers.Count(p => p.EndsWith("(Child)")), s = d.Passengers.Count(p => p.EndsWith("(Senior)"));
            var cls = Enum.Parse<TravelClass>(d.Trip.TravelClass);

            vm.OnwardFlights = await _search.SearchAsync(new SearchRequest(oa, da, newDate, newDate, cls, a, c, s, "price"), ct);
            if (d.IsRoundTrip)
                vm.ReturnFlights = await _search.SearchAsync(new SearchRequest(da, oa, newReturn!.Value, newReturn.Value, cls, a, c, s, "price"), ct);

            decimal retMin = vm.ReturnFlights?.Select(f => f.TotalPrice).DefaultIfEmpty(0).Min() ?? 0;
            foreach (var f in vm.OnwardFlights) f.FareDifference = f.TotalPrice + retMin - d.Trip.Amount;   // final difference is recalculated on confirm
            if (vm.ReturnFlights != null) foreach (var f in vm.ReturnFlights) f.FareDifference = null;
            if (!vm.OnwardFlights.Any() || (d.IsRoundTrip && vm.ReturnFlights!.Count == 0))
                vm.ErrorMessage = "No flights are available for those dates, so rescheduling is not possible. Try different dates.";
            return vm;
        }
    }
}
