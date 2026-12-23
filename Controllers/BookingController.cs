using AeroFlow.Domain;
using AeroFlow.Models;
using AeroFlow.Options;
using AeroFlow.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;

namespace AeroFlow.Controllers
{
    /// <summary>Guests can search but must sign in to block or buy; [Authorize] sends them to the login page.</summary>
    [Authorize]
    public class BookingController : Controller
    {
        private readonly IFlightSearchService _search;
        private readonly IBookingService _bookings;
        private readonly IPricingService _pricing;
        private readonly UserManager<ApplicationUser> _users;
        private readonly AeroFlowOptions _o;
        private readonly ISeatService _seats;

        public BookingController(IFlightSearchService search, IBookingService bookings, IPricingService pricing, UserManager<ApplicationUser> users, IOptions<AeroFlowOptions> o, ISeatService seats)
        { _seats = seats; _search = search; _bookings = bookings; _pricing = pricing; _users = users; _o = o.Value; }

        // GET: /Booking/Reservation?onward=12-40&returnKey=..&travelClass=..&adults=..
        [HttpGet]
        public async Task<IActionResult> Reservation(string onward, string? returnKey, string travelClass = "Business", int adults = 1, int children = 0, int seniors = 0, string smokingPreference = "NonSmoking")
        {
            var user = await _users.GetUserAsync(User);
            var vm = new ReservationViewModel { OnwardKey = onward, ReturnKey = returnKey, TravelClass = travelClass, Adults = adults, Children = children, Seniors = seniors, SmokingPreference = smokingPreference };
            for (int i = 0; i < adults; i++) vm.Passengers.Add(new PassengerInput { Type = "Adult", FirstName = i == 0 ? user!.FirstName : "", LastName = i == 0 ? user!.LastName : "" });
            for (int i = 0; i < children; i++) vm.Passengers.Add(new PassengerInput { Type = "Child" });
            for (int i = 0; i < seniors; i++) vm.Passengers.Add(new PassengerInput { Type = "Senior" });
            if (!await FillAsync(vm, user!)) return View("Reservation", vm);
            return View(vm);
        }

        // POST: block or purchase through the shared booking service.
        [HttpPost]
        public async Task<IActionResult> Confirm(ReservationViewModel model)
        {
            var user = await _users.GetUserAsync(User);
            if (!ModelState.IsValid) { await FillAsync(model, user!); return View("Reservation", model); }

            var result = await _bookings.CreateAsync(new CreateBookingRequest
            {
                UserId = user!.Id, OnwardKey = model.OnwardKey, ReturnKey = model.ReturnKey, TravelClass = Enum.Parse<TravelClass>(model.TravelClass),
                Adults = model.Adults, Children = model.Children, Seniors = model.Seniors, Smoking = model.SmokingPreference == "Smoking",
                Passengers = model.Passengers, Mode = model.Mode == "block" ? BookingMode.Block : BookingMode.Purchase,
                SeatPicks = model.SeatPicks ?? new List<string>()
            });
            if (!result.Success) { await FillAsync(model, user); model.ErrorMessage = result.Error; return View("Reservation", model); }

            TempData["BookingMessage"] = result.Value!.Message;
            return RedirectToAction("BookingDetails", "Customer", new { bookingRef = result.Value.Reference });
        }

        /// <summary>Loads flights, price, blocking eligibility and refund rules into the view model.</summary>
        private async Task<bool> FillAsync(ReservationViewModel vm, ApplicationUser user)
        {
            var cls = Enum.Parse<TravelClass>(vm.TravelClass);
            var on = await _search.BuildOptionAsync(vm.OnwardKey, cls, vm.Adults, vm.Children, vm.Seniors);
            if (on.Option == null) { vm.ErrorMessage = on.Error; return false; }
            vm.Flight = on.Option;
            decimal total = on.Option.TotalPrice;
            if (!string.IsNullOrWhiteSpace(vm.ReturnKey))
            {
                var r = await _search.BuildOptionAsync(vm.ReturnKey, cls, vm.Adults, vm.Children, vm.Seniors);
                if (r.Option == null) { vm.ErrorMessage = r.Error; return false; }
                vm.ReturnFlight = r.Option; total += r.Option.TotalPrice;
            }
            vm.TotalPrice = total; vm.PriceTier = on.Option.PriceTier; vm.CardLast4 = user.CardLast4;
            var firstDep = on.Option.Segments.First().DepartureUtc;
            vm.CanBlock = _bookings.CanBlock(firstDep, DateTime.UtcNow);
            if (vm.CanBlock) vm.BlockExpiresLocal = Infrastructure.TimeZoneHelper.ToLocal(_bookings.BlockExpiry(firstDep), "UTC");
            else { vm.BlockMessage = $"Blocking is not available because departure is within {_o.BlockingMinimumDays} days. Would you like to purchase the ticket instead?"; vm.Mode = "purchase"; }
            // One seat map per leg so the customer can pick seats (optional).
            vm.SeatMaps.Clear();
            foreach (var leg in vm.Flight.Segments.Concat(vm.ReturnFlight?.Segments ?? new()))
            {
                var map = await _seats.BuildMapAsync(leg.ScheduleId, cls, null, false);
                if (map != null) vm.SeatMaps.Add(map);
            }
            vm.CancellationPolicy = _search.CancellationPolicyText();
            vm.RefundRules = _pricing.RefundRules.Select(r => new RefundRuleRow { Range = $"{r.MinDaysBeforeDeparture}+ days before departure", Percent = r.RefundPercent }).ToList();
            return true;
        }
    }
}
