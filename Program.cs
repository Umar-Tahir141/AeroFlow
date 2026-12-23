using AeroFlow.Data;
using AeroFlow.Domain;
using AeroFlow.Options;
using AeroFlow.Services;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

var builder = WebApplication.CreateBuilder(args);

// Optional machine-specific overrides (copy appsettings.Local.template.json -> appsettings.Local.json).
builder.Configuration.AddJsonFile("appsettings.Local.json", optional: true, reloadOnChange: true);

// ---- Database ----
builder.Services.AddDbContext<ApplicationDbContext>(o =>
    o.UseSqlServer(builder.Configuration.GetConnectionString("DefaultConnection")));

// ---- Identity (users in schema usr) ----
builder.Services.AddIdentity<ApplicationUser, IdentityRole>(o =>
{
    o.User.RequireUniqueEmail = true;
    o.Password.RequiredLength = 8;
    o.Password.RequireDigit = true;
    o.Password.RequireUppercase = true;
    o.Password.RequireLowercase = true;
    o.Password.RequireNonAlphanumeric = false;
    o.Lockout.MaxFailedAccessAttempts = 5;
})
.AddEntityFrameworkStores<ApplicationDbContext>()
.AddDefaultTokenProviders();

builder.Services.ConfigureApplicationCookie(o =>
{
    o.LoginPath = "/Account/Login";
    o.AccessDeniedPath = "/Account/AccessDenied";
    // Staff and admin pages send visitors to the Staff Login page; everything else uses the customer login.
    o.Events.OnRedirectToLogin = ctx =>
    {
        var staffArea = ctx.Request.Path.StartsWithSegments("/Staff") || ctx.Request.Path.StartsWithSegments("/Admin");
        ctx.Response.Redirect(staffArea ? ctx.RedirectUri.Replace("/Account/Login", "/Account/StaffLogin") : ctx.RedirectUri);
        return Task.CompletedTask;
    };
    o.ExpireTimeSpan = TimeSpan.FromHours(8);
    o.SlidingExpiration = true;
});

// ---- Authorization policies ----
builder.Services.AddAuthorizationBuilder()
    .AddPolicy(Policies.StaffOnly, p => p.RequireRole(Roles.Clerk, Roles.Admin))
    .AddPolicy(Policies.AdminOnly, p => p.RequireRole(Roles.Admin));

// ---- Data Protection: encrypts saved card numbers. Keys persist so data survives restarts. ----
builder.Services.AddDataProtection()
    .SetApplicationName("AeroFlow")
    .PersistKeysToFileSystem(new DirectoryInfo(Path.Combine(builder.Environment.ContentRootPath, "App_Data", "keys")));

// ---- Options ----
builder.Services.Configure<AeroFlowOptions>(builder.Configuration.GetSection(AeroFlowOptions.SectionName));
builder.Services.Configure<PaymentOptions>(builder.Configuration.GetSection(PaymentOptions.SectionName));
builder.Services.Configure<EmailOptions>(builder.Configuration.GetSection(EmailOptions.SectionName));
builder.Services.Configure<SeedOptions>(builder.Configuration.GetSection(SeedOptions.SectionName));

// ---- Application services (dependency injection) ----
builder.Services.AddScoped<ICardProtector, CardProtector>();
builder.Services.AddScoped<IAppEmailSender, EmailService>();
builder.Services.AddScoped<IPaymentService, SimulatedPaymentService>();   // NO external gateway
builder.Services.AddScoped<IPricingService, PricingService>();
builder.Services.AddScoped<ICityResolver, CityResolver>();
builder.Services.AddScoped<IFlightSearchService, FlightSearchService>();
builder.Services.AddScoped<ISkyMilesService, SkyMilesService>();
builder.Services.AddScoped<IReminderService, ReminderService>();
// BookingService does the work; the decorator emails the customer after each successful operation.
builder.Services.AddScoped<BookingService>();
builder.Services.AddScoped<IBookingService, NotifyingBookingService>();
builder.Services.AddScoped<IDashboardService, DashboardService>();
builder.Services.AddScoped<ITicketPdfService, TicketPdfService>();
builder.Services.AddScoped<ISeatService, SeatService>();
builder.Services.AddScoped<IConfigurationService, ConfigurationService>();
// Deactivating a staff account invalidates their login within a minute.
builder.Services.Configure<SecurityStampValidatorOptions>(o => o.ValidationInterval = TimeSpan.FromMinutes(1));
builder.Services.AddScoped<IBookingQueryService, BookingQueryService>();
builder.Services.AddScoped<IRescheduleSearchService, RescheduleSearchService>();
builder.Services.AddScoped<ICatalogService, CatalogService>();
builder.Services.AddScoped<IScheduleGenerator, ScheduleGenerator>();
builder.Services.AddScoped<IStaffAdminService, StaffAdminService>();
builder.Services.AddHostedService<MaintenanceHostedService>();

// All POST forms are protected by anti-forgery tokens automatically.
builder.Services.AddControllersWithViews(o =>
{
    o.Filters.Add(new AutoValidateAntiforgeryTokenAttribute());
    // View-model strings default to "" and are filled server-side; only explicit [Required] rules should validate.
    o.SuppressImplicitRequiredAttributeForNonNullableReferenceTypes = true;
});

var app = builder.Build();

// ---- Centralized exception handling: every unhandled error is logged and shown on /Home/Error ----
app.UseExceptionHandler("/Home/Error");
app.UseStatusCodePagesWithReExecute("/Home/Error", "?code={0}");
if (!app.Environment.IsDevelopment()) app.UseHsts();

app.UseHttpsRedirection();
app.UseStaticFiles();
app.UseRouting();
app.UseAuthentication();
app.UseAuthorization();
app.MapStaticAssets();
app.MapControllerRoute(name: "default", pattern: "{controller=Home}/{action=Index}/{id?}").WithStaticAssets();

// Migrate + idempotent seed on startup.
using (var scope = app.Services.CreateScope())
{
    try { await DbInitializer.InitializeAsync(scope.ServiceProvider); }
    catch (Exception ex)
    {
        scope.ServiceProvider.GetRequiredService<ILoggerFactory>().CreateLogger("Startup")
            .LogCritical(ex, "Database initialisation failed. Did you run 'dotnet ef migrations add' and 'dotnet ef database update'?");
        throw;
    }
}
app.Run();
