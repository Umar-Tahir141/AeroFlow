using AeroFlow.Domain;
using AeroFlow.Infrastructure;
using AeroFlow.Models;
using AeroFlow.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;

namespace AeroFlow.Controllers
{
    /// <summary>Customer dashboard: every action requires sign-in and only ever touches the signed-in user's data.</summary>
    [Authorize]
    public class CustomerController : Controller
    {
        private readonly UserManager<ApplicationUser> _users;
        private readonly IBookingQueryService _query;
        private readonly IBookingService _bookings;
        private readonly IFlightSearchService _search;
        private readonly ICityResolver _cities;
        private readonly ICardProtector _cards;
        private readonly IRescheduleSearchService _reschedule;
        private readonly IDashboardService _dash;
        private readonly ITicketPdfService _tickets;

        public CustomerController(UserManager<ApplicationUser> users, IBookingQueryService query, IBookingService bookings,
            IFlightSearchService search, ICityResolver cities, ICardProtector cards, IRescheduleSearchService reschedule, IDashboardService dash, ITicketPdfService tickets)
        { _users = users; _query = query; _bookings = bookings; _search = search; _cities = cities; _cards = cards; _reschedule = reschedule; _dash = dash; _tickets = tickets; }

        private ProfileViewModel ToProfile(ApplicationUser u) => new()
        {
            UserName = u.UserName ?? "", FirstName = u.FirstName, LastName = u.LastName, Email = u.Email ?? "", Phone = u.PhoneNumber ?? "",
            Address = u.Address ?? "", Sex = u.Sex ?? "", Age = u.Age, CardLast4 = u.CardLast4, SkyMiles = u.SkyMiles
        };

        public async Task<IActionResult> Dashboard()
        {
            var user = (await _users.GetUserAsync(User))!;
            var trips = await _query.GetTripsAsync(user.Id);
            var vm = new CustomerDashboardViewModel
            {
                Profile = ToProfile(user),
                UpcomingTrips = trips.Where(t => t.TravelDate >= DateTime.Today.AddDays(-1) && (t.Status == "Confirmed" || t.Status == "Blocked")).OrderBy(t => t.TravelDate).ToList(),
                BlockedCount = trips.Count(t => t.Status == "Blocked"),
                ConfirmedCount = trips.Count(t => t.Status == "Confirmed"),
                Insights = await _dash.CustomerAsync(user.Id)
            };
            return View(vm);
        }

        public async Task<IActionResult> MyTrips() => View(await _query.GetTripsAsync(_users.GetUserId(User)!));

        public async Task<IActionResult> BookingDetails(string bookingRef)
        {
            var d = await _query.GetDetailsAsync(_users.GetUserId(User)!, bookingRef);
            return d == null ? NotFound() : View(d);
        }

        // Downloads the e-ticket as a PDF (confirmed bookings only).
        public async Task<IActionResult> DownloadTicket(string bookingRef)
        {
            var r = await _tickets.BuildAsync(_users.GetUserId(User)!, bookingRef);
            if (!r.Success) { TempData["BookingError"] = r.Error; return RedirectToAction("BookingDetails", new { bookingRef }); }
            return File(r.Value!.Bytes, "application/pdf", r.Value.FileName);
        }

        public async Task<IActionResult> ManageBooking(string bookingRef)
        {
            var d = await _query.GetDetailsAsync(_users.GetUserId(User)!, bookingRef);
            return d == null ? NotFound() : View(d);
        }

        [HttpPost]
        public async Task<IActionResult> Cancel(string bookingRef)
        {
            var r = await _bookings.CancelAsync(_users.GetUserId(User)!, bookingRef);
            TempData[r.Success ? "BookingMessage" : "BookingError"] = r.Success ? r.Value!.Message : r.Error;
            return r.Success ? RedirectToAction("MyTrips") : RedirectToAction("ManageBooking", new { bookingRef });
        }

        // Customer enters a blocking number and pays to confirm (PDF section 14).
        [HttpPost]
        public async Task<IActionResult> ConfirmBlock(string blockingNumber)
        {
            if (string.IsNullOrWhiteSpace(blockingNumber)) { TempData["BookingError"] = "Enter your blocking number."; return RedirectToAction("MyTrips"); }
            var r = await _bookings.ConfirmBlockAsync(_users.GetUserId(User)!, blockingNumber);
            if (r.Success) { TempData["BookingMessage"] = r.Value!.Message; return RedirectToAction("BookingDetails", new { bookingRef = r.Value.Reference }); }
            TempData["BookingError"] = r.Error;
            return RedirectToAction("MyTrips");
        }

        // Step 1 of rescheduling: choose new dates -> alternatives are searched with the normal search engine.
        [HttpPost]
        public async Task<IActionResult> Reschedule(string bookingRef, DateTime newDate, DateTime? newReturnDate)
        {
            var uid = _users.GetUserId(User)!;
            var d = await _query.GetDetailsAsync(uid, bookingRef);
            if (d == null) return NotFound();
            if (!d.CanReschedule) { TempData["BookingError"] = d.RescheduleBlockedReason ?? "This ticket cannot be rescheduled."; return RedirectToAction("ManageBooking", new { bookingRef }); }

            return View("RescheduleOptions", await _reschedule.BuildAsync(d, newDate, newReturnDate));
        }

        // Step 2: apply the chosen flights (fare difference charged/credited by the service).
        [HttpPost]
        public async Task<IActionResult> RescheduleConfirm(string bookingRef, string onward, string? returnKey)
        {
            var r = await _bookings.RescheduleAsync(_users.GetUserId(User)!, bookingRef, onward, returnKey);
            if (r.Success) { TempData["BookingMessage"] = r.Value!.Message; return RedirectToAction("BookingDetails", new { bookingRef = r.Value.Reference }); }
            TempData["BookingError"] = r.Error;
            return RedirectToAction("ManageBooking", new { bookingRef });
        }

        [HttpGet]
        public async Task<IActionResult> Profile() => View(ToProfile((await _users.GetUserAsync(User))!));

        [HttpPost]
        public async Task<IActionResult> Profile(ProfileViewModel model)
        {
            var user = (await _users.GetUserAsync(User))!;
            model.UserName = user.UserName ?? ""; model.SkyMiles = user.SkyMiles; model.CardLast4 = user.CardLast4;
            if (!string.IsNullOrWhiteSpace(model.NewCardNumber) && !_cards.IsValid(model.NewCardNumber))
                ModelState.AddModelError(nameof(model.NewCardNumber), "Card number must be exactly 16 digits. Never enter the CVV.");
            if (!ModelState.IsValid) return View(model);

            user.FirstName = model.FirstName.Trim(); user.LastName = model.LastName.Trim(); user.Address = model.Address; user.Sex = model.Sex; user.Age = model.Age;
            user.PhoneNumber = model.Phone;
            if (!string.Equals(user.Email, model.Email, StringComparison.OrdinalIgnoreCase)) { var er = await _users.SetEmailAsync(user, model.Email); if (!er.Succeeded) { foreach (var e in er.Errors) ModelState.AddModelError("", e.Description); return View(model); } }
            if (!string.IsNullOrWhiteSpace(model.NewCardNumber)) (user.EncryptedCardNumber, user.CardLast4) = _cards.Protect(model.NewCardNumber);
            var res = await _users.UpdateAsync(user);
            if (!res.Succeeded) { foreach (var e in res.Errors) ModelState.AddModelError("", e.Description); return View(model); }
            TempData["ProfileSaved"] = "Your profile has been updated.";
            return RedirectToAction("Profile");
        }

        public IActionResult FlightStatus() => View(new FlightStatusViewModel());

        [HttpPost]
        public async Task<IActionResult> FlightStatus(FlightStatusViewModel model)
        {
            model.Searched = true;
            if (ModelState.IsValid) model.Result = await _query.FindTripAsync(_users.GetUserId(User)!, model.ConfirmationNumber!);
            return View(model);
        }
    }
}
