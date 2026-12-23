using AeroFlow.Domain;
using AeroFlow.Models;
using AeroFlow.Options;
using Microsoft.Extensions.Options;
using AeroFlow.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;

namespace AeroFlow.Controllers
{
    /// <summary>Registration with email OTP, login, forgot-password with OTP, logout.</summary>
    public class AccountController : Controller
    {
        private const int OtpMinutes = 5;
        private readonly UserManager<ApplicationUser> _users;
        private readonly SignInManager<ApplicationUser> _signIn;
        private readonly ICardProtector _cards;
        private readonly IAppEmailSender _email;
        private readonly SeedOptions _seed;
        private readonly IStaffAdminService _admin;

        public AccountController(UserManager<ApplicationUser> users, SignInManager<ApplicationUser> signIn, ICardProtector cards, IAppEmailSender email, IOptions<SeedOptions> seed, IStaffAdminService admin)
        { _users = users; _signIn = signIn; _cards = cards; _email = email; _seed = seed.Value; _admin = admin; }

        private async Task<bool> IsStaffAsync(ApplicationUser u) => await _users.IsInRoleAsync(u, Roles.Admin) || await _users.IsInRoleAsync(u, Roles.Clerk);
        /// <summary>The single hard-coded admin account: never OTP-gated, never locked out.</summary>
        private static string LockedMessage(ApplicationUser u) =>
            u.LockoutEnd.HasValue && u.LockoutEnd.Value > DateTimeOffset.UtcNow.AddYears(1)
                ? "This account has been deactivated. Please contact an administrator."
                : "Too many attempts. Try again in a few minutes.";
        private bool IsProtected(ApplicationUser u) =>
            string.Equals(u.Email, _seed.AdminEmail, StringComparison.OrdinalIgnoreCase);

        // ---- helpers ------------------------------------------------------
        /// <summary>Generates a 6-digit code (Identity e-mail token provider) and mails it.</summary>
        private async Task<bool> SendOtpAsync(ApplicationUser user, string purpose)
        {
            var code = await _users.GenerateTwoFactorTokenAsync(user, TokenOptions.DefaultEmailProvider);
            return await _email.SendAsync(user.Email!, $"Your AeroFlow code: {code}", EmailTemplates.Otp(user.FirstName, code, purpose, OtpMinutes));
        }

        /// <summary>Checks the code; wrong guesses count toward account lockout.</summary>
        private async Task<bool> CheckOtpAsync(ApplicationUser user, string code)
        {
            if (await _users.IsLockedOutAsync(user)) return false;
            if (await _users.VerifyTwoFactorTokenAsync(user, TokenOptions.DefaultEmailProvider, code)) return true;
            await _users.AccessFailedAsync(user);
            return false;
        }

        // ---- login --------------------------------------------------------
        [HttpGet]
        public IActionResult Login(string? returnUrl = null)
        {
            ViewData["ReturnUrl"] = returnUrl;
            return View(new LoginViewModel());
        }

        [HttpPost]
        public async Task<IActionResult> Login(LoginViewModel model, string? returnUrl = null)
        {
            ViewData["ReturnUrl"] = returnUrl;
            if (!ModelState.IsValid) return View(model);

            // The PDF identifies users by "User ID"; email is accepted as well.
            var user = await _users.FindByNameAsync(model.Login!) ?? await _users.FindByEmailAsync(model.Login!);
            if (user == null) { ModelState.AddModelError("", "Invalid User ID/email or password."); return View(model); }

            bool isStaff = await IsStaffAsync(user), isProtected = IsProtected(user);

            // Staff must use the Staff Login page: with correct staff credentials show a pop-up there, but do NOT sign in here.
            if (isStaff && await _users.CheckPasswordAsync(user, model.Password!))
            {
                ViewData["StaffRedirect"] = true;
                ModelState.Clear();
                return View(new LoginViewModel());
            }

            // Unverified e-mail: customers get a new code after a correct password. Staff and the demo accounts never need an OTP.
            if (!user.EmailConfirmed && !isStaff && !isProtected && await _users.CheckPasswordAsync(user, model.Password!))
            {
                await SendOtpAsync(user, "verify your email address");
                TempData["OtpInfo"] = "Please verify your email first. We sent a new 6-digit code.";
                return RedirectToAction("VerifyEmail", new { email = user.Email });
            }
            if (isProtected) await _users.SetLockoutEndDateAsync(user, null);

            var result = await _signIn.PasswordSignInAsync(user, model.Password!, model.RememberMe, lockoutOnFailure: !isProtected);
            if (result.IsLockedOut) { ModelState.AddModelError("", LockedMessage(user)); return View(model); }
            if (!result.Succeeded) { ModelState.AddModelError("", "Invalid User ID/email or password."); return View(model); }

            if (!string.IsNullOrEmpty(returnUrl) && Url.IsLocalUrl(returnUrl)) return Redirect(returnUrl);
            if (await _users.IsInRoleAsync(user, Roles.Admin) || await _users.IsInRoleAsync(user, Roles.Clerk))
                return RedirectToAction("Index", "Staff");
            return RedirectToAction("Dashboard", "Customer");
        }

        // ---- staff login: no OTP, no sign-up link. Only Clerk/Admin accounts are accepted. ----
        [HttpGet]
        public IActionResult StaffLogin(string? returnUrl = null)
        {
            ViewData["ReturnUrl"] = returnUrl;
            return View(new LoginViewModel());
        }

        [HttpPost]
        public async Task<IActionResult> StaffLogin(LoginViewModel model, string? returnUrl = null)
        {
            ViewData["ReturnUrl"] = returnUrl;
            if (!ModelState.IsValid) return View(model);

            var user = await _users.FindByNameAsync(model.Login!) ?? await _users.FindByEmailAsync(model.Login!);
            // Same message for "no such user" and "not staff" so the page does not reveal which accounts exist.
            if (user == null || !await IsStaffAsync(user)) { ModelState.AddModelError("", "Invalid staff credentials."); return View(model); }

            bool isProtected = IsProtected(user);
            if (isProtected) await _users.SetLockoutEndDateAsync(user, null);
            var result = await _signIn.PasswordSignInAsync(user, model.Password!, model.RememberMe, lockoutOnFailure: !isProtected);
            if (result.IsLockedOut) { ModelState.AddModelError("", LockedMessage(user)); return View(model); }
            if (!result.Succeeded)
            {
                await _admin.LogAsync(user.Id, user.UserName ?? "", "StaffLoginFailed", "Wrong password");
                ModelState.AddModelError("", "Invalid staff credentials."); return View(model);
            }
            await _admin.LogAsync(user.Id, user.UserName ?? "", "StaffLogin", "Signed in");

            if (!string.IsNullOrEmpty(returnUrl) && Url.IsLocalUrl(returnUrl)) return Redirect(returnUrl);
            return RedirectToAction("Index", "Staff");
        }

        // ---- registration + email OTP ------------------------------------
        [HttpGet]
        public IActionResult Register() => View(new RegisterViewModel());

        [HttpPost]
        public async Task<IActionResult> Register(RegisterViewModel model)
        {
            if (!_cards.IsValid(model.CardNumber)) ModelState.AddModelError(nameof(model.CardNumber), "Card number must be exactly 16 digits. Never enter the CVV.");
            if (!ModelState.IsValid) return View(model);

            var (enc, last4) = _cards.Protect(model.CardNumber!);
            var user = new ApplicationUser
            {
                UserName = model.UserName, Email = model.Email, PhoneNumber = model.Phone, FirstName = model.FirstName!.Trim(), LastName = model.LastName!.Trim(),
                Address = model.Address, Sex = model.Sex, Age = model.Age, EncryptedCardNumber = enc, CardLast4 = last4, SkyMiles = 0,   // Sky Miles start at zero
                EmailConfirmed = false
            };
            var result = await _users.CreateAsync(user, model.Password!);
            if (!result.Succeeded)
            {
                foreach (var e in result.Errors) ModelState.AddModelError("", e.Description);
                return View(model);
            }
            await _users.AddToRoleAsync(user, Roles.Customer);

            bool sent = await SendOtpAsync(user, "verify your email address");
            TempData["OtpInfo"] = sent ? $"We sent a 6-digit code to {user.Email}." : "Account created, but the email could not be sent. Use \"Resend code\".";
            return RedirectToAction("VerifyEmail", new { email = user.Email });
        }

        [HttpGet]
        public IActionResult VerifyEmail(string email) => View(new VerifyEmailViewModel { Email = email });

        [HttpPost]
        public async Task<IActionResult> VerifyEmail(VerifyEmailViewModel model)
        {
            if (!ModelState.IsValid) return View(model);
            var user = await _users.FindByEmailAsync(model.Email);
            if (user == null || !await CheckOtpAsync(user, model.Code!))
            { ModelState.AddModelError("", "That code is wrong or has expired. Request a new one."); return View(model); }

            user.EmailConfirmed = true;
            await _users.UpdateAsync(user);
            await _users.ResetAccessFailedCountAsync(user);
            await _email.SendAsync(user.Email!, "Welcome to AeroFlow", EmailTemplates.Alert(user.FirstName, "Your email is verified and your account is ready. Search flights, block seats for free, and earn Sky Miles on every trip."));
            TempData["RegisterSuccess"] = "Email verified. You can sign in now.";
            return RedirectToAction("Login");
        }

        [HttpPost]
        public async Task<IActionResult> ResendCode(string email)
        {
            var user = await _users.FindByEmailAsync(email ?? "");
            if (user != null && !user.EmailConfirmed) await SendOtpAsync(user, "verify your email address");
            TempData["OtpInfo"] = "If the account exists, a new code was sent.";
            return RedirectToAction("VerifyEmail", new { email });
        }

        // ---- forgot / reset password with OTP ------------------------------
        [HttpGet]
        public IActionResult ForgotPassword() => View(new ForgotPasswordViewModel());

        [HttpPost]
        public async Task<IActionResult> ForgotPassword(ForgotPasswordViewModel model)
        {
            if (!ModelState.IsValid) return View(model);
            var user = await _users.FindByEmailAsync(model.Email!);
            if (user != null) await SendOtpAsync(user, "reset your password");
            // Same answer whether or not the account exists (no account enumeration).
            TempData["OtpInfo"] = "If an account exists for that email, a 6-digit code was sent.";
            return RedirectToAction("ResetPassword", new { email = model.Email });
        }

        [HttpGet]
        public IActionResult ResetPassword(string email) => View(new ResetPasswordViewModel { Email = email });

        [HttpPost]
        public async Task<IActionResult> ResetPassword(ResetPasswordViewModel model)
        {
            if (!ModelState.IsValid) return View(model);
            var user = await _users.FindByEmailAsync(model.Email);
            if (user == null || !await CheckOtpAsync(user, model.Code!))
            { ModelState.AddModelError("", "That code is wrong or has expired."); return View(model); }

            var token = await _users.GeneratePasswordResetTokenAsync(user);
            var res = await _users.ResetPasswordAsync(user, token, model.Password!);
            if (!res.Succeeded) { foreach (var e in res.Errors) ModelState.AddModelError("", e.Description); return View(model); }

            await _users.ResetAccessFailedCountAsync(user);
            await _email.SendAsync(user.Email!, "Your AeroFlow password was changed", EmailTemplates.Alert(user.FirstName, "Your password was just changed. If this was not you, contact support immediately."));
            TempData["RegisterSuccess"] = "Password updated. Please sign in.";
            return RedirectToAction("Login");
        }

        [HttpPost]
        public async Task<IActionResult> Logout()
        {
            await _signIn.SignOutAsync();
            return RedirectToAction("Index", "Home");
        }

        [AllowAnonymous]
        public IActionResult AccessDenied() => View();
    }
}
