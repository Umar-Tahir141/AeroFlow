using AeroFlow.Data;
using AeroFlow.Domain;
using AeroFlow.Options;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace AeroFlow.Services
{
    public interface IReminderService
    {
        /// <summary>Sends the 21-day reminder for one blocked booking if it is due and not yet sent.</summary>
        Task<bool> SendIfDueAsync(int bookingId, CancellationToken ct = default);
        /// <summary>Sends every due reminder. Returns the number sent.</summary>
        Task<int> ProcessDueAsync(CancellationToken ct = default);
    }

    /// <summary>
    /// PDF section 13: blocked users get an email reminder three weeks before departure.
    /// If a block is created after that moment (but blocking is still allowed) the reminder goes out
    /// immediately. A guarded UPDATE flips Pending -> Sent so the same reminder can never be sent twice.
    /// </summary>
    public class ReminderService : IReminderService
    {
        private readonly ApplicationDbContext _db;
        private readonly IAppEmailSender _email;
        private readonly AeroFlowOptions _o;
        public ReminderService(ApplicationDbContext db, IAppEmailSender email, IOptions<AeroFlowOptions> o) { _db = db; _email = email; _o = o.Value; }

        public async Task<bool> SendIfDueAsync(int bookingId, CancellationToken ct = default)
        {
            var b = await _db.Bookings.AsNoTracking().Include(x => x.User)
                .FirstOrDefaultAsync(x => x.Id == bookingId && x.Status == BookingStatus.Blocked && x.ReminderStatus == ReminderStatus.Pending, ct);
            if (b == null) return false;
            if (DateTime.UtcNow < b.FirstDepartureUtc.AddDays(-_o.ReminderDaysBeforeDeparture)) return false;   // not due yet

            // Claim the reminder atomically; if another worker got it first, rows == 0 and we stop.
            int pending = (int)ReminderStatus.Pending, sent = (int)ReminderStatus.Sent, id = b.Id; var now = DateTime.UtcNow;
            int rows = await _db.Database.ExecuteSqlInterpolatedAsync(
                $"UPDATE resv.Bookings SET ReminderStatus = {sent}, ReminderSentUtc = {now} WHERE Id = {id} AND ReminderStatus = {pending}");
            if (rows != 1) return false;

            await _email.SendAsync(b.User.Email!, $"AeroFlow reminder: confirm blocked ticket {b.BlockingNumber}",
                $"Hello {b.User.FirstName},\n\nYour blocked ticket {b.BlockingNumber} departs on {b.FirstDepartureUtc:dd MMM yyyy HH:mm} UTC.\n" +
                $"Please confirm it before {b.BlockExpiresUtc:dd MMM yyyy HH:mm} UTC ({_o.BlockingMinimumDays} days before departure); after that the seats are released automatically.\n\n" +
                "Note: payments in this system are simulated.\n\nAeroFlow", ct);
            return true;
        }

        public async Task<int> ProcessDueAsync(CancellationToken ct = default)
        {
            var cutoff = DateTime.UtcNow.AddDays(_o.ReminderDaysBeforeDeparture);
            var ids = await _db.Bookings.Where(b => b.Status == BookingStatus.Blocked && b.ReminderStatus == ReminderStatus.Pending && b.FirstDepartureUtc <= cutoff)
                .Select(b => b.Id).ToListAsync(ct);
            int n = 0;
            foreach (var id in ids) if (await SendIfDueAsync(id, ct)) n++;
            return n;
        }
    }
}
