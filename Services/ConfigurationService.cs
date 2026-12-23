using System.Globalization;
using AeroFlow.Data;
using AeroFlow.Domain;
using AeroFlow.Models;
using AeroFlow.Options;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace AeroFlow.Services
{
    public interface IConfigurationService
    {
        /// <summary>Seeds the DB tables from appsettings on first run, then applies the DB values to the live options.</summary>
        Task LoadAsync(CancellationToken ct = default);
        AdminConfigVm Current();
        Task<ServiceResult<string>> SaveRefundRulesAsync(List<RefundRule> rules, string staff);
        Task<ServiceResult<string>> SaveTiersAsync(List<PricingTier> tiers, string staff);
        Task<ServiceResult<string>> SaveSettingsAsync(SettingsForm f, string staff);
    }

    /// <summary>
    /// Admin-managed configuration. The values live in the database; after every change they are copied into the
    /// shared AeroFlowOptions instance, so pricing, cancellation and booking rules change immediately for everyone.
    /// </summary>
    public class ConfigurationService : IConfigurationService
    {
        private static readonly object Gate = new();
        private readonly ApplicationDbContext _db;
        private readonly AeroFlowOptions _o;
        public ConfigurationService(ApplicationDbContext db, IOptions<AeroFlowOptions> o) { _db = db; _o = o.Value; }

        private static string Inv(decimal d) => d.ToString(CultureInfo.InvariantCulture);

        public async Task LoadAsync(CancellationToken ct = default)
        {
            if (!await _db.CancellationRules.AnyAsync(ct))
            {
                _db.CancellationRules.AddRange(_o.RefundRules.Select(r => new CancellationRule { MinDaysBeforeDeparture = r.MinDaysBeforeDeparture, RefundPercent = r.RefundPercent }));
                await _db.SaveChangesAsync(ct);
            }
            if (!await _db.PricingTierRules.AnyAsync(ct))
            {
                _db.PricingTierRules.AddRange(_o.PricingTiers.Select(t => new PricingTierRule { MinDaysBeforeDeparture = t.MinDaysBeforeDeparture, Multiplier = t.Multiplier, Label = t.Label }));
                await _db.SaveChangesAsync(ct);
            }
            var rules = await _db.CancellationRules.AsNoTracking().OrderByDescending(r => r.MinDaysBeforeDeparture).ToListAsync(ct);
            var tiers = await _db.PricingTierRules.AsNoTracking().OrderByDescending(r => r.MinDaysBeforeDeparture).ToListAsync(ct);
            var settings = await _db.SystemSettings.AsNoTracking().ToDictionaryAsync(s => s.Key, s => s.Value, ct);

            lock (Gate)
            {
                _o.RefundRules = rules.Select(r => new RefundRule { MinDaysBeforeDeparture = r.MinDaysBeforeDeparture, RefundPercent = r.RefundPercent }).ToList();
                _o.PricingTiers = tiers.Select(t => new PricingTier { MinDaysBeforeDeparture = t.MinDaysBeforeDeparture, Multiplier = t.Multiplier, Label = t.Label }).ToList();
                int I(string k, int cur) => settings.TryGetValue(k, out var v) && int.TryParse(v, out var x) ? x : cur;
                decimal D(string k, decimal cur) => settings.TryGetValue(k, out var v) && decimal.TryParse(v, NumberStyles.Any, CultureInfo.InvariantCulture, out var x) ? x : cur;
                _o.BlockingMinimumDays = I(nameof(_o.BlockingMinimumDays), _o.BlockingMinimumDays);
                _o.ReminderDaysBeforeDeparture = I(nameof(_o.ReminderDaysBeforeDeparture), _o.ReminderDaysBeforeDeparture);
                _o.MaxAdvanceBookingDays = I(nameof(_o.MaxAdvanceBookingDays), _o.MaxAdvanceBookingDays);
                _o.MinimumLayoverMinutes = I(nameof(_o.MinimumLayoverMinutes), _o.MinimumLayoverMinutes);
                _o.MaxPassengersPerBooking = I(nameof(_o.MaxPassengersPerBooking), _o.MaxPassengersPerBooking);
                _o.ChildFareFactor = D(nameof(_o.ChildFareFactor), _o.ChildFareFactor);
                _o.SeniorFareFactor = D(nameof(_o.SeniorFareFactor), _o.SeniorFareFactor);
            }
        }

        public AdminConfigVm Current() => new()
        {
            RefundRules = _o.RefundRules.OrderByDescending(r => r.MinDaysBeforeDeparture).ToList(),
            Tiers = _o.PricingTiers.OrderByDescending(t => t.MinDaysBeforeDeparture).ToList(),
            Settings = new SettingsForm
            {
                BlockingMinimumDays = _o.BlockingMinimumDays, ReminderDaysBeforeDeparture = _o.ReminderDaysBeforeDeparture, MaxAdvanceBookingDays = _o.MaxAdvanceBookingDays,
                MinimumLayoverMinutes = _o.MinimumLayoverMinutes, MaxPassengersPerBooking = _o.MaxPassengersPerBooking, ChildFareFactor = _o.ChildFareFactor, SeniorFareFactor = _o.SeniorFareFactor
            }
        };

        private async Task Log(string staff, string action, string details)
        {
            _db.StaffActionLogs.Add(new StaffActionLog { StaffUserId = "", StaffName = staff, Action = action, Details = details });
            await _db.SaveChangesAsync();
        }

        public async Task<ServiceResult<string>> SaveRefundRulesAsync(List<RefundRule> rules, string staff)
        {
            if (rules.Count == 0) return ServiceResult<string>.Fail("Add at least one cancellation rule.");
            if (rules.Any(r => r.MinDaysBeforeDeparture < 0 || r.MinDaysBeforeDeparture > 365)) return ServiceResult<string>.Fail("Days before departure must be 0-365.");
            if (rules.Any(r => r.RefundPercent < 0 || r.RefundPercent > 100)) return ServiceResult<string>.Fail("Refund percentage must be 0-100.");
            if (rules.GroupBy(r => r.MinDaysBeforeDeparture).Any(g => g.Count() > 1)) return ServiceResult<string>.Fail("Two rules have the same day threshold.");
            if (!rules.Any(r => r.MinDaysBeforeDeparture == 0)) return ServiceResult<string>.Fail("Include a rule for 0 days (cancelling at the last minute), otherwise some cancellations have no rule.");

            await using var tx = await _db.Database.BeginTransactionAsync();
            _db.CancellationRules.RemoveRange(await _db.CancellationRules.ToListAsync());
            await _db.SaveChangesAsync();
            _db.CancellationRules.AddRange(rules.Select(r => new CancellationRule { MinDaysBeforeDeparture = r.MinDaysBeforeDeparture, RefundPercent = r.RefundPercent }));
            await _db.SaveChangesAsync();
            await tx.CommitAsync();
            await LoadAsync();
            await Log(staff, "UpdateCancellationPolicy", string.Join("; ", rules.OrderByDescending(r => r.MinDaysBeforeDeparture).Select(r => $"{r.MinDaysBeforeDeparture}+d={r.RefundPercent}%")));
            return ServiceResult<string>.Ok("Cancellation policy saved. It applies to all new refunds immediately.");
        }

        public async Task<ServiceResult<string>> SaveTiersAsync(List<PricingTier> tiers, string staff)
        {
            if (tiers.Count == 0) return ServiceResult<string>.Fail("Add at least one pricing tier.");
            if (tiers.Any(t => t.Multiplier < 0.3m || t.Multiplier > 5m)) return ServiceResult<string>.Fail("Multipliers must be between 0.30 and 5.00.");
            if (tiers.Any(t => t.MinDaysBeforeDeparture < 0 || t.MinDaysBeforeDeparture > 365)) return ServiceResult<string>.Fail("Days before departure must be 0-365.");
            if (tiers.GroupBy(t => t.MinDaysBeforeDeparture).Any(g => g.Count() > 1)) return ServiceResult<string>.Fail("Two tiers have the same day threshold.");
            if (!tiers.Any(t => t.MinDaysBeforeDeparture == 0)) return ServiceResult<string>.Fail("Include a tier for 0 days (last-minute purchases).");
            foreach (var t in tiers) if (string.IsNullOrWhiteSpace(t.Label)) t.Label = "Tier";

            await using var tx = await _db.Database.BeginTransactionAsync();
            _db.PricingTierRules.RemoveRange(await _db.PricingTierRules.ToListAsync());
            await _db.SaveChangesAsync();
            _db.PricingTierRules.AddRange(tiers.Select(t => new PricingTierRule { MinDaysBeforeDeparture = t.MinDaysBeforeDeparture, Multiplier = t.Multiplier, Label = t.Label.Trim() }));
            await _db.SaveChangesAsync();
            await tx.CommitAsync();
            await LoadAsync();
            await Log(staff, "UpdatePricingTiers", string.Join("; ", tiers.OrderByDescending(t => t.MinDaysBeforeDeparture).Select(t => $"{t.MinDaysBeforeDeparture}+d x{t.Multiplier}")));
            return ServiceResult<string>.Ok("Pricing tiers saved. New searches use them immediately.");
        }

        public async Task<ServiceResult<string>> SaveSettingsAsync(SettingsForm f, string staff)
        {
            if (f.ReminderDaysBeforeDeparture < f.BlockingMinimumDays)
                return ServiceResult<string>.Fail("The reminder must be sent at or before the blocking deadline (reminder days >= blocking days).");
            var values = new Dictionary<string, string>
            {
                [nameof(f.BlockingMinimumDays)] = f.BlockingMinimumDays.ToString(), [nameof(f.ReminderDaysBeforeDeparture)] = f.ReminderDaysBeforeDeparture.ToString(),
                [nameof(f.MaxAdvanceBookingDays)] = f.MaxAdvanceBookingDays.ToString(), [nameof(f.MinimumLayoverMinutes)] = f.MinimumLayoverMinutes.ToString(),
                [nameof(f.MaxPassengersPerBooking)] = f.MaxPassengersPerBooking.ToString(), [nameof(f.ChildFareFactor)] = Inv(f.ChildFareFactor), [nameof(f.SeniorFareFactor)] = Inv(f.SeniorFareFactor)
            };
            var existing = await _db.SystemSettings.ToDictionaryAsync(s => s.Key);
            foreach (var (k, v) in values)
            {
                if (existing.TryGetValue(k, out var row)) { row.Value = v; row.UpdatedUtc = DateTime.UtcNow; row.UpdatedBy = staff; }
                else _db.SystemSettings.Add(new SystemSetting { Key = k, Value = v, UpdatedBy = staff });
            }
            await _db.SaveChangesAsync();
            await LoadAsync();
            await Log(staff, "UpdateSystemSettings", string.Join(", ", values.Select(kv => $"{kv.Key}={kv.Value}")));
            return ServiceResult<string>.Ok("System settings saved. Existing blocks keep their original expiry date; new bookings use the new values.");
        }
    }
}
