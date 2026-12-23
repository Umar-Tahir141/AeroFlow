using AeroFlow.Domain;
using AeroFlow.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;

namespace AeroFlow.Controllers
{
    /// <summary>
    /// Seat maps. Customers see and change seats on their own bookings; clerks/admins can do it for any booking
    /// and can open the full seat map of any flight (with passenger names).
    /// </summary>
    [Authorize]
    public class SeatsController : Controller
    {
        private readonly ISeatService _seats;
        private readonly UserManager<ApplicationUser> _users;
        private readonly IStaffAdminService _admin;

        public SeatsController(ISeatService seats, UserManager<ApplicationUser> users, IStaffAdminService admin) { _seats = seats; _users = users; _admin = admin; }

        private bool IsStaff => User.IsInRole(Roles.Admin) || User.IsInRole(Roles.Clerk);

        [HttpGet]
        public async Task<IActionResult> Booking(string bookingRef)
        {
            var r = await _seats.BookingSeatsAsync(_users.GetUserId(User)!, bookingRef, IsStaff);
            if (!r.Success)
            {
                TempData[IsStaff ? "StaffError" : "BookingError"] = r.Error;
                return IsStaff ? RedirectToAction("ReservationDetail", "Staff", new { bookingRef }) : RedirectToAction("BookingDetails", "Customer", new { bookingRef });
            }
            return View(r.Value);
        }

        [HttpPost]
        public async Task<IActionResult> Change(string bookingRef, int segmentId, int passengerId, int seatId)
        {
            var r = await _seats.ChangeSeatAsync(_users.GetUserId(User)!, IsStaff, bookingRef, segmentId, passengerId, seatId);
            TempData[r.Success ? "SeatMessage" : "SeatError"] = r.Success ? r.Value : r.Error;
            if (IsStaff && r.Success) await _admin.LogAsync(_users.GetUserId(User)!, User.Identity?.Name ?? "staff", "ChangeSeat", $"{bookingRef}: {r.Value}");
            return RedirectToAction("Booking", new { bookingRef });
        }

        // Clerk/Admin: the cabin of one dated flight with passenger names.
        [HttpGet, Authorize(Policy = Policies.StaffOnly)]
        public async Task<IActionResult> Flight(int scheduleId)
        {
            var vm = await _seats.FlightMapAsync(scheduleId);
            return vm == null ? NotFound() : View(vm);
        }
    }
}
