using AeroFlow.Data;
using AeroFlow.Domain;
using Microsoft.EntityFrameworkCore;

namespace AeroFlow.Services
{
    /// <summary>
    /// Decorator around BookingService: runs the real operation, then emails the customer an alert
    /// (block, purchase, confirmation, cancellation, reschedule, expiry). No booking logic lives here.
    /// </summary>
    public class NotifyingBookingService : IBookingService
    {
        private readonly BookingService _inner;
        private readonly ApplicationDbContext _db;
        private readonly IAppEmailSender _email;

        public NotifyingBookingService(BookingService inner, ApplicationDbContext db, IAppEmailSender email)
        { _inner = inner; _db = db; _email = email; }

        public bool CanBlock(DateTime d, DateTime n) => _inner.CanBlock(d, n);
        public DateTime BlockExpiry(DateTime d) => _inner.BlockExpiry(d);
        public Task<ServiceResult<CancelPreview>> PreviewCancellationAsync(string u, string r, bool s = false, CancellationToken ct = default) => _inner.PreviewCancellationAsync(u, r, s, ct);

        public async Task<ServiceResult<BookingOutcome>> CreateAsync(CreateBookingRequest req, CancellationToken ct = default)
        {
            var r = await _inner.CreateAsync(req, ct);
            if (r.Success) await NotifyAsync(r.Value!.BookingId,
                r.Value.Status == BookingStatus.Blocked ? $"Seats blocked: {r.Value.Reference}" : $"Ticket confirmed: {r.Value.Reference}", r.Value.Message);
            return r;
        }

        public async Task<ServiceResult<BookingOutcome>> ConfirmBlockAsync(string userId, string blockingNumber, string? staffName = null, CancellationToken ct = default)
        {
            var r = await _inner.ConfirmBlockAsync(userId, blockingNumber, staffName, ct);
            if (r.Success) await NotifyAsync(r.Value!.BookingId, $"Blocked ticket confirmed: {r.Value.Reference}", r.Value.Message);
            return r;
        }

        public async Task<ServiceResult<BookingOutcome>> CancelAsync(string userId, string reference, bool isStaff = false, string? staffName = null, CancellationToken ct = default)
        {
            var r = await _inner.CancelAsync(userId, reference, isStaff, staffName, ct);
            if (r.Success) await NotifyAsync(r.Value!.BookingId, $"Booking cancelled: {r.Value.Reference}", r.Value.Message);
            return r;
        }

        public async Task<ServiceResult<BookingOutcome>> RescheduleAsync(string userId, string confirmationNumber, string newOnwardKey, string? newReturnKey, bool isStaff = false, string? staffName = null, CancellationToken ct = default)
        {
            var r = await _inner.RescheduleAsync(userId, confirmationNumber, newOnwardKey, newReturnKey, isStaff, staffName, ct);
            if (r.Success) await NotifyAsync(r.Value!.BookingId, $"Booking rescheduled: {r.Value.Reference}", r.Value.Message);
            return r;
        }

        public async Task<int> ExpireDueBlocksAsync(CancellationToken ct = default)
        {
            var now = DateTime.UtcNow;
            // Remember who is about to lose a block, then tell them once the release succeeded.
            var due = await _db.Bookings.AsNoTracking().Where(b => b.Status == BookingStatus.Blocked && b.BlockExpiresUtc != null && b.BlockExpiresUtc <= now)
                .Select(b => new { b.Id, b.BlockingNumber, b.User.Email, b.User.FirstName }).ToListAsync(ct);
            int n = await _inner.ExpireDueBlocksAsync(ct);
            foreach (var d in due)
                if (!string.IsNullOrEmpty(d.Email))
                    await _email.SendAsync(d.Email, $"Block expired: {d.BlockingNumber}",
                        EmailTemplates.Alert(d.FirstName, $"Your blocked ticket {d.BlockingNumber} was not confirmed in time, so the held seats were released."), ct);
            return n;
        }

        private async Task NotifyAsync(int bookingId, string subject, string message)
        {
            var u = await _db.Bookings.AsNoTracking().Where(b => b.Id == bookingId).Select(b => new { b.User.Email, b.User.FirstName }).FirstOrDefaultAsync();
            if (u?.Email != null) await _email.SendAsync(u.Email, subject, EmailTemplates.Alert(u.FirstName, message));
        }
    }
}
