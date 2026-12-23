using AeroFlow.Data;
using AeroFlow.Domain;
using Microsoft.EntityFrameworkCore;

namespace AeroFlow.Services
{
    public interface ISkyMilesService
    {
        /// <summary>Credits distance x passengers. Idempotent per booking. Caller owns the DB transaction.</summary>
        Task<int> CreditAsync(Booking booking, string note);
        /// <summary>Reverses what was earned for the booking. Idempotent. Caller owns the transaction.</summary>
        Task<int> ReverseAsync(Booking booking, string note);
        /// <summary>Adjusts miles after a reschedule changed the distance. Idempotent per key.</summary>
        Task<int> AdjustAsync(Booking booking, int newMilesTotal, string key, string note);
        int Calculate(double distanceKm, int passengers);
    }

    /// <summary>
    /// Sky Miles = route distance (km) x passengers (connecting journeys sum their segments).
    /// A unique IdempotencyKey column stops duplicate credits/deductions even under concurrent requests.
    /// </summary>
    public class SkyMilesService : ISkyMilesService
    {
        private readonly ApplicationDbContext _db;
        public SkyMilesService(ApplicationDbContext db) => _db = db;

        public int Calculate(double distanceKm, int passengers) => (int)Math.Round(distanceKm) * passengers;

        public async Task<int> CreditAsync(Booking b, string note)
        {
            var key = $"EARN:{b.Id}";
            if (await _db.SkyMilesTransactions.AnyAsync(t => t.IdempotencyKey == key)) return 0;
            int miles = Calculate(b.TotalDistanceKm, b.PassengerCount);
            return await ApplyAsync(b, SkyMilesTransactionType.Earn, miles, key, note);
        }

        public async Task<int> ReverseAsync(Booking b, string note)
        {
            var key = $"REVERSE:{b.Id}";
            if (await _db.SkyMilesTransactions.AnyAsync(t => t.IdempotencyKey == key)) return 0;
            int earned = await _db.SkyMilesTransactions
                .Where(t => t.BookingId == b.Id && (t.Type == SkyMilesTransactionType.Earn || t.Type == SkyMilesTransactionType.Adjustment))
                .SumAsync(t => (int?)t.Miles) ?? 0;
            if (earned <= 0) return 0;
            return await ApplyAsync(b, SkyMilesTransactionType.Reverse, -earned, key, note);
        }

        public async Task<int> AdjustAsync(Booking b, int newMilesTotal, string key, string note)
        {
            if (await _db.SkyMilesTransactions.AnyAsync(t => t.IdempotencyKey == key)) return 0;
            int current = await _db.SkyMilesTransactions
                .Where(t => t.BookingId == b.Id && (t.Type == SkyMilesTransactionType.Earn || t.Type == SkyMilesTransactionType.Adjustment))
                .SumAsync(t => (int?)t.Miles) ?? 0;
            int delta = newMilesTotal - current;
            if (delta == 0) return 0;
            return await ApplyAsync(b, SkyMilesTransactionType.Adjustment, delta, key, note);
        }

        private async Task<int> ApplyAsync(Booking b, SkyMilesTransactionType type, int delta, string key, string note)
        {
            var user = await _db.Users.FirstAsync(u => u.Id == b.UserId);
            int newBalance = Math.Max(0, user.SkyMiles + delta);     // balance never goes below zero
            int applied = newBalance - user.SkyMiles;
            user.SkyMiles = newBalance;
            _db.SkyMilesTransactions.Add(new SkyMilesTransaction
            {
                UserId = user.Id, BookingId = b.Id, Type = type, Miles = applied,
                BalanceAfter = newBalance, IdempotencyKey = key, Note = note
            });
            await _db.SaveChangesAsync();
            return applied;
        }
    }
}
