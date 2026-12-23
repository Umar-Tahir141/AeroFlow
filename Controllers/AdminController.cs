using AeroFlow.Data;
using AeroFlow.Domain;
using AeroFlow.Models;
using AeroFlow.Options;
using AeroFlow.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace AeroFlow.Controllers
{
    /// <summary>Administrator-only area: policies and configuration, Clerk accounts, seat-map editor and staff activity log.</summary>
    [Authorize(Policy = Policies.AdminOnly)]
    public class AdminController : Controller
    {
        private readonly IConfigurationService _config;
        private readonly UserManager<ApplicationUser> _users;
        private readonly ApplicationDbContext _db;
        private readonly ISeatService _seats;
        private readonly IStaffAdminService _admin;
        private readonly SeedOptions _seed;

        public AdminController(IConfigurationService config, UserManager<ApplicationUser> users, ApplicationDbContext db, ISeatService seats,
            IStaffAdminService admin, Microsoft.Extensions.Options.IOptions<SeedOptions> seed)
        { _config = config; _users = users; _db = db; _seats = seats; _admin = admin; _seed = seed.Value; }

        private string Me => User.Identity?.Name ?? "admin";
        private IActionResult Back(string action, ServiceResult<string> r)
        { TempData[r.Success ? "StaffMessage" : "StaffError"] = r.Success ? r.Value : r.Error; return RedirectToAction(action); }

        // ------------------------------------------------------------ configuration
        [HttpGet] public IActionResult Config() => View(_config.Current());

        [HttpPost]
        public async Task<IActionResult> SaveRefundRules(int[] minDays, int[] percent)
        {
            if (minDays.Length != percent.Length) return Back("Config", ServiceResult<string>.Fail("Invalid form data."));
            var rules = minDays.Select((d, i) => new RefundRule { MinDaysBeforeDeparture = d, RefundPercent = percent[i] }).ToList();
            return Back("Config", await _config.SaveRefundRulesAsync(rules, Me));
        }

        [HttpPost]
        public async Task<IActionResult> SaveTiers(int[] tierDays, decimal[] multiplier, string[] label)
        {
            if (tierDays.Length != multiplier.Length || tierDays.Length != label.Length) return Back("Config", ServiceResult<string>.Fail("Invalid form data."));
            var tiers = tierDays.Select((d, i) => new PricingTier { MinDaysBeforeDeparture = d, Multiplier = multiplier[i], Label = label[i] ?? "" }).ToList();
            return Back("Config", await _config.SaveTiersAsync(tiers, Me));
        }

        [HttpPost]
        public async Task<IActionResult> SaveSettings(SettingsForm form)
        {
            if (!ModelState.IsValid)
                return Back("Config", ServiceResult<string>.Fail(string.Join(" ", ModelState.Values.SelectMany(v => v.Errors).Select(e => e.ErrorMessage))));
            return Back("Config", await _config.SaveSettingsAsync(form, Me));
        }

        // ------------------------------------------------------------ staff accounts (create / edit / deactivate)
        [HttpGet]
        public async Task<IActionResult> StaffAccounts()
        {
            var vm = new StaffAccountsVm();
            foreach (var role in new[] { Roles.Clerk, Roles.Admin })
                foreach (var u in await _users.GetUsersInRoleAsync(role))
                    vm.Rows.Add(new StaffAccountRow
                    {
                        Id = u.Id, UserName = u.UserName ?? "", Email = u.Email ?? "", FirstName = u.FirstName, LastName = u.LastName, Phone = u.PhoneNumber ?? "", Address = u.Address ?? "",
                        Role = role, Active = !(u.LockoutEnd.HasValue && u.LockoutEnd.Value > DateTimeOffset.UtcNow.AddYears(1)),
                        IsProtected = string.Equals(u.Email, _seed.AdminEmail, StringComparison.OrdinalIgnoreCase)
                    });
            vm.Rows = vm.Rows.OrderBy(r => r.Role).ThenBy(r => r.LastName).ToList();
            return View(vm);
        }

        [HttpPost]
        public async Task<IActionResult> CreateStaff(string userName, string email, string firstName, string lastName, string? phone, string? address, string password)
        {
            if (string.IsNullOrWhiteSpace(userName) || string.IsNullOrWhiteSpace(email) || string.IsNullOrWhiteSpace(firstName) || string.IsNullOrWhiteSpace(lastName))
                return Back("StaffAccounts", ServiceResult<string>.Fail("User ID, email and first/last name are required."));
            var user = new ApplicationUser
            {
                UserName = userName.Trim(), Email = email.Trim(), EmailConfirmed = true,      // staff never need an email OTP
                FirstName = firstName.Trim(), LastName = lastName.Trim(), PhoneNumber = phone, Address = address ?? "", Sex = "Other", Age = 30
            };
            var res = await _users.CreateAsync(user, password ?? "");
            if (!res.Succeeded) return Back("StaffAccounts", ServiceResult<string>.Fail(string.Join(" ", res.Errors.Select(e => e.Description))));
            await _users.AddToRoleAsync(user, Roles.Clerk);
            await _admin.LogAsync(_users.GetUserId(User)!, Me, "CreateClerk", $"{user.UserName} <{user.Email}>");
            return Back("StaffAccounts", ServiceResult<string>.Ok($"Clerk account {user.UserName} created. They sign in at /Account/StaffLogin (no OTP)."));
        }

        [HttpPost]
        public async Task<IActionResult> EditStaff(string id, string email, string firstName, string lastName, string? phone, string? address, string? newPassword)
        {
            var user = await _users.FindByIdAsync(id);
            if (user == null || !await _users.IsInRoleAsync(user, Roles.Clerk)) return Back("StaffAccounts", ServiceResult<string>.Fail("Only Clerk accounts can be edited here."));
            user.FirstName = firstName.Trim(); user.LastName = lastName.Trim(); user.PhoneNumber = phone; user.Address = address ?? "";
            if (!string.Equals(user.Email, email, StringComparison.OrdinalIgnoreCase))
            {
                var er = await _users.SetEmailAsync(user, email.Trim());
                if (!er.Succeeded) return Back("StaffAccounts", ServiceResult<string>.Fail(string.Join(" ", er.Errors.Select(e => e.Description))));
                user.EmailConfirmed = true;
            }
            var res = await _users.UpdateAsync(user);
            if (!res.Succeeded) return Back("StaffAccounts", ServiceResult<string>.Fail(string.Join(" ", res.Errors.Select(e => e.Description))));
            if (!string.IsNullOrWhiteSpace(newPassword))
            {
                var token = await _users.GeneratePasswordResetTokenAsync(user);
                var pr = await _users.ResetPasswordAsync(user, token, newPassword);
                if (!pr.Succeeded) return Back("StaffAccounts", ServiceResult<string>.Fail("Details saved, but the password was rejected: " + string.Join(" ", pr.Errors.Select(e => e.Description))));
            }
            await _admin.LogAsync(_users.GetUserId(User)!, Me, "EditClerk", $"{user.UserName}{(string.IsNullOrWhiteSpace(newPassword) ? "" : " (password reset)")}");
            return Back("StaffAccounts", ServiceResult<string>.Ok($"Clerk account {user.UserName} updated."));
        }

        [HttpPost]
        public async Task<IActionResult> SetStaffActive(string id, bool active)
        {
            var user = await _users.FindByIdAsync(id);
            if (user == null || !await _users.IsInRoleAsync(user, Roles.Clerk)) return Back("StaffAccounts", ServiceResult<string>.Fail("Only Clerk accounts can be deactivated here."));
            await _users.SetLockoutEnabledAsync(user, true);
            await _users.SetLockoutEndDateAsync(user, active ? null : DateTimeOffset.MaxValue);   // deactivated = locked out forever
            if (active) await _users.ResetAccessFailedCountAsync(user);
            await _users.UpdateSecurityStampAsync(user);                                          // signs the person out soon
            await _admin.LogAsync(_users.GetUserId(User)!, Me, active ? "ReactivateClerk" : "DeactivateClerk", user.UserName ?? "");
            return Back("StaffAccounts", ServiceResult<string>.Ok($"Account {user.UserName} {(active ? "reactivated" : "deactivated")}."));
        }

        // ------------------------------------------------------------ staff activity log
        [HttpGet]
        public async Task<IActionResult> AuditLog(string? staff, string? action, DateTime? from, DateTime? to)
        {
            var q = _db.StaffActionLogs.AsNoTracking().AsQueryable();
            if (!string.IsNullOrWhiteSpace(staff)) q = q.Where(l => l.StaffName == staff);
            if (!string.IsNullOrWhiteSpace(action)) q = q.Where(l => l.Action == action);
            if (from.HasValue) q = q.Where(l => l.CreatedUtc >= from.Value.Date);
            if (to.HasValue) q = q.Where(l => l.CreatedUtc < to.Value.Date.AddDays(1));
            return View(new StaffAuditVm
            {
                Staff = staff, Action = action, From = from, To = to,
                Rows = await q.OrderByDescending(l => l.CreatedUtc).Take(300).Select(l => new AuditRow { DateUtc = l.CreatedUtc, Staff = l.StaffName, Action = l.Action, Details = l.Details }).ToListAsync(),
                Staffs = await _db.StaffActionLogs.Select(l => l.StaffName).Distinct().OrderBy(n => n).ToListAsync(),
                Actions = await _db.StaffActionLogs.Select(l => l.Action).Distinct().OrderBy(n => n).ToListAsync()
            });
        }

        // ------------------------------------------------------------ seat-map editor
        [HttpGet]
        public async Task<IActionResult> SeatMapEditor(int id)
        {
            var vm = await _seats.LayoutAsync(id);
            return vm == null ? NotFound() : View(vm);
        }

        [HttpPost]
        public async Task<IActionResult> SaveSeatMap([FromBody] SeatMapSaveDto dto)
        {
            var r = await _seats.SaveLayoutAsync(dto.AircraftId, dto.Seats, Me);
            return Json(new { ok = r.Success, message = r.Success ? r.Value : r.Error });
        }
    }
}
