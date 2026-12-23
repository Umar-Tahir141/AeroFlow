using AeroFlow.Domain;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;
using Route = AeroFlow.Domain.Route;

namespace AeroFlow.Data
{
    /// <summary>
    /// Single EF Core context mapped onto three logical databases (SQL schemas):
    /// usr = User DB, sched = Flight Schedule DB, resv = Reservation DB.
    /// </summary>
    public class ApplicationDbContext : IdentityDbContext<ApplicationUser>
    {
        public ApplicationDbContext(DbContextOptions<ApplicationDbContext> options) : base(options) { }

        // sched
        public DbSet<City> Cities => Set<City>();
        public DbSet<Airport> Airports => Set<Airport>();
        public DbSet<Airline> Airlines => Set<Airline>();
        public DbSet<Aircraft> Aircraft => Set<Aircraft>();
        public DbSet<AircraftSeat> AircraftSeats => Set<AircraftSeat>();
        public DbSet<Route> Routes => Set<Route>();
        public DbSet<Flight> Flights => Set<Flight>();
        public DbSet<FlightSchedule> FlightSchedules => Set<FlightSchedule>();
        public DbSet<FlightFare> FlightFares => Set<FlightFare>();
        // resv
        public DbSet<FlightSeatInventory> FlightSeatInventories => Set<FlightSeatInventory>();
        public DbSet<Booking> Bookings => Set<Booking>();
        public DbSet<BookingSegment> BookingSegments => Set<BookingSegment>();
        public DbSet<Passenger> Passengers => Set<Passenger>();
        public DbSet<BookingPassenger> BookingPassengers => Set<BookingPassenger>();
        public DbSet<PaymentTransaction> PaymentTransactions => Set<PaymentTransaction>();
        public DbSet<Cancellation> Cancellations => Set<Cancellation>();
        public DbSet<RefundTransaction> RefundTransactions => Set<RefundTransaction>();
        public DbSet<RescheduleHistory> RescheduleHistories => Set<RescheduleHistory>();
        public DbSet<BookingStatusHistory> BookingStatusHistories => Set<BookingStatusHistory>();
        // usr
        public DbSet<SkyMilesTransaction> SkyMilesTransactions => Set<SkyMilesTransaction>();
        public DbSet<StaffActionLog> StaffActionLogs => Set<StaffActionLog>();
        // seats + admin configuration
        public DbSet<SeatAssignment> SeatAssignments => Set<SeatAssignment>();
        public DbSet<CancellationRule> CancellationRules => Set<CancellationRule>();
        public DbSet<PricingTierRule> PricingTierRules => Set<PricingTierRule>();
        public DbSet<SystemSetting> SystemSettings => Set<SystemSetting>();

        protected override void OnModelCreating(ModelBuilder b)
        {
            base.OnModelCreating(b);

            // ---- seat maps and admin-managed configuration ----
            b.Entity<SeatAssignment>(e =>
            {
                e.ToTable("SeatAssignments", "resv");
                e.HasIndex(x => new { x.FlightScheduleId, x.AircraftSeatId }).IsUnique();   // one passenger per seat per flight
                e.HasIndex(x => new { x.BookingSegmentId, x.PassengerId }).IsUnique();      // one seat per passenger per segment
                e.HasOne(x => x.BookingSegment).WithMany().HasForeignKey(x => x.BookingSegmentId).OnDelete(DeleteBehavior.Cascade);
                e.HasOne(x => x.Passenger).WithMany().HasForeignKey(x => x.PassengerId).OnDelete(DeleteBehavior.Restrict);
                e.HasOne(x => x.FlightSchedule).WithMany().HasForeignKey(x => x.FlightScheduleId).OnDelete(DeleteBehavior.Restrict);
                e.HasOne(x => x.AircraftSeat).WithMany().HasForeignKey(x => x.AircraftSeatId).OnDelete(DeleteBehavior.Restrict);
            });
            b.Entity<CancellationRule>(e =>
            {
                e.ToTable("CancellationRules", "resv", t => t.HasCheckConstraint("CK_CancelRule_Percent", "[RefundPercent] BETWEEN 0 AND 100"));
                e.HasIndex(x => x.MinDaysBeforeDeparture).IsUnique();
            });
            b.Entity<PricingTierRule>(e => { e.ToTable("PricingTierRules", "resv"); e.HasIndex(x => x.MinDaysBeforeDeparture).IsUnique(); });
            b.Entity<SystemSetting>().ToTable("SystemSettings", "resv");

            // ---- usr schema: Identity tables + user-owned data ----
            b.Entity<ApplicationUser>().ToTable("Users", "usr");
            b.Entity<IdentityRole>().ToTable("Roles", "usr");
            b.Entity<IdentityUserRole<string>>().ToTable("UserRoles", "usr");
            b.Entity<IdentityUserClaim<string>>().ToTable("UserClaims", "usr");
            b.Entity<IdentityUserLogin<string>>().ToTable("UserLogins", "usr");
            b.Entity<IdentityRoleClaim<string>>().ToTable("RoleClaims", "usr");
            b.Entity<IdentityUserToken<string>>().ToTable("UserTokens", "usr");

            b.Entity<SkyMilesTransaction>(e =>
            {
                e.ToTable("SkyMilesTransactions", "usr");
                // Unique key = duplicate credits/deductions are rejected by the database itself.
                e.HasIndex(x => x.IdempotencyKey).IsUnique();
                e.HasIndex(x => new { x.UserId, x.CreatedUtc });
                e.HasOne(x => x.User).WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Restrict);
                e.HasOne(x => x.Booking).WithMany().HasForeignKey(x => x.BookingId).OnDelete(DeleteBehavior.Restrict);
            });
            b.Entity<StaffActionLog>(e => { e.ToTable("StaffActionLogs", "usr"); e.HasIndex(x => x.CreatedUtc); });

            // ---- sched schema ----
            b.Entity<City>(e =>
            {
                e.ToTable("Cities", "sched");
                e.HasIndex(x => x.Name);                       // ambiguous-name lookups
                e.HasIndex(x => new { x.Name, x.Country, x.Region }).IsUnique();
            });
            b.Entity<Airport>(e =>
            {
                e.ToTable("Airports", "sched");
                e.HasIndex(x => x.IataCode).IsUnique();
                e.HasOne(x => x.City).WithMany(c => c.Airports).HasForeignKey(x => x.CityId).OnDelete(DeleteBehavior.Restrict);
            });
            b.Entity<Airline>(e => { e.ToTable("Airlines", "sched"); e.HasIndex(x => x.IataCode).IsUnique(); });
            b.Entity<Aircraft>(e =>
            {
                e.ToTable("Aircraft", "sched");
                e.HasIndex(x => x.Registration).IsUnique();
                e.HasOne(x => x.Airline).WithMany().HasForeignKey(x => x.AirlineId).OnDelete(DeleteBehavior.Restrict);
            });
            b.Entity<AircraftSeat>(e =>
            {
                e.ToTable("AircraftSeats", "sched");
                e.HasIndex(x => new { x.AircraftId, x.Row, x.Letter }).IsUnique();
                e.HasOne(x => x.Aircraft).WithMany(a => a.Seats).HasForeignKey(x => x.AircraftId).OnDelete(DeleteBehavior.Cascade);
            });
            b.Entity<Route>(e =>
            {
                e.ToTable("Routes", "sched", t => t.HasCheckConstraint("CK_Route_Airports", "[OriginAirportId] <> [DestinationAirportId]"));
                e.HasIndex(x => new { x.OriginAirportId, x.DestinationAirportId }).IsUnique();
                e.HasOne(x => x.OriginAirport).WithMany().HasForeignKey(x => x.OriginAirportId).OnDelete(DeleteBehavior.Restrict);
                e.HasOne(x => x.DestinationAirport).WithMany().HasForeignKey(x => x.DestinationAirportId).OnDelete(DeleteBehavior.Restrict);
            });
            b.Entity<Flight>(e =>
            {
                e.ToTable("Flights", "sched");
                e.HasIndex(x => x.FlightNumber).IsUnique();
                e.HasOne(x => x.Route).WithMany().HasForeignKey(x => x.RouteId).OnDelete(DeleteBehavior.Restrict);
                e.HasOne(x => x.Airline).WithMany().HasForeignKey(x => x.AirlineId).OnDelete(DeleteBehavior.Restrict);
                e.HasOne(x => x.Aircraft).WithMany().HasForeignKey(x => x.AircraftId).OnDelete(DeleteBehavior.Restrict);
            });
            b.Entity<FlightSchedule>(e =>
            {
                e.ToTable("FlightSchedules", "sched", t => t.HasCheckConstraint("CK_Schedule_Times", "[ArrivalUtc] > [DepartureUtc]"));
                e.HasIndex(x => new { x.FlightId, x.DepartureUtc }).IsUnique();   // one operation per flight per departure
                e.HasIndex(x => x.DepartureUtc);                                    // search window scans
                e.HasOne(x => x.Flight).WithMany().HasForeignKey(x => x.FlightId).OnDelete(DeleteBehavior.Restrict);
            });
            b.Entity<FlightFare>(e =>
            {
                e.ToTable("FlightFares", "sched");
                e.HasIndex(x => new { x.FlightId, x.TravelClass }).IsUnique();
                e.HasOne(x => x.Flight).WithMany(f => f.Fares).HasForeignKey(x => x.FlightId).OnDelete(DeleteBehavior.Cascade);
            });

            // ---- resv schema ----
            b.Entity<FlightSeatInventory>(e =>
            {
                e.ToTable("FlightSeatInventories", "resv", t => t.HasCheckConstraint("CK_Inventory_NoOverbooking",
                    "[BlockedSeats] >= 0 AND [SoldSeats] >= 0 AND [TotalSeats] >= 0 AND [BlockedSeats] + [SoldSeats] <= [TotalSeats]"));
                e.HasIndex(x => new { x.FlightScheduleId, x.TravelClass }).IsUnique();
                e.HasOne(x => x.FlightSchedule).WithMany(s => s.Inventory).HasForeignKey(x => x.FlightScheduleId).OnDelete(DeleteBehavior.Restrict);
            });
            b.Entity<Booking>(e =>
            {
                e.ToTable("Bookings", "resv");
                e.HasIndex(x => x.BlockingNumber).IsUnique().HasFilter("[BlockingNumber] IS NOT NULL");
                e.HasIndex(x => x.ConfirmationNumber).IsUnique().HasFilter("[ConfirmationNumber] IS NOT NULL");
                e.HasIndex(x => new { x.UserId, x.Status });
                e.HasIndex(x => new { x.Status, x.BlockExpiresUtc });   // expiry job
                e.HasOne(x => x.User).WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Restrict);
                e.Ignore(x => x.PassengerCount);
            });
            b.Entity<BookingSegment>(e =>
            {
                e.ToTable("BookingSegments", "resv");
                e.HasIndex(x => new { x.BookingId, x.Sequence });
                e.HasIndex(x => x.FlightScheduleId);
                e.HasOne(x => x.Booking).WithMany(k => k.Segments).HasForeignKey(x => x.BookingId).OnDelete(DeleteBehavior.Cascade);
                e.HasOne(x => x.FlightSchedule).WithMany().HasForeignKey(x => x.FlightScheduleId).OnDelete(DeleteBehavior.Restrict);
            });
            b.Entity<Passenger>().ToTable("Passengers", "resv");
            b.Entity<BookingPassenger>(e =>
            {
                e.ToTable("BookingPassengers", "resv");
                e.HasKey(x => new { x.BookingId, x.PassengerId });
                e.HasOne(x => x.Booking).WithMany(k => k.BookingPassengers).HasForeignKey(x => x.BookingId).OnDelete(DeleteBehavior.Cascade);
                e.HasOne(x => x.Passenger).WithMany().HasForeignKey(x => x.PassengerId).OnDelete(DeleteBehavior.Restrict);
            });
            b.Entity<PaymentTransaction>(e =>
            {
                e.ToTable("PaymentTransactions", "resv");
                e.HasIndex(x => x.Reference).IsUnique();
                e.HasOne(x => x.Booking).WithMany(k => k.Payments).HasForeignKey(x => x.BookingId).OnDelete(DeleteBehavior.Restrict);
            });
            b.Entity<Cancellation>(e =>
            {
                e.ToTable("Cancellations", "resv");
                e.HasIndex(x => x.CancellationNumber).IsUnique();
                e.HasOne(x => x.Booking).WithMany(k => k.Cancellations).HasForeignKey(x => x.BookingId).OnDelete(DeleteBehavior.Restrict);
            });
            b.Entity<RefundTransaction>(e =>
            {
                e.ToTable("RefundTransactions", "resv");
                e.HasIndex(x => x.Reference).IsUnique();
                e.HasOne(x => x.Booking).WithMany().HasForeignKey(x => x.BookingId).OnDelete(DeleteBehavior.Restrict);
                e.HasOne(x => x.Cancellation).WithMany(c => c.Refunds).HasForeignKey(x => x.CancellationId).OnDelete(DeleteBehavior.Restrict);
            });
            b.Entity<RescheduleHistory>(e =>
            {
                e.ToTable("RescheduleHistories", "resv");
                e.HasOne(x => x.Booking).WithMany(k => k.Reschedules).HasForeignKey(x => x.BookingId).OnDelete(DeleteBehavior.Restrict);
            });
            b.Entity<BookingStatusHistory>(e =>
            {
                e.ToTable("BookingStatusHistories", "resv");
                e.HasOne(x => x.Booking).WithMany(k => k.StatusHistory).HasForeignKey(x => x.BookingId).OnDelete(DeleteBehavior.Restrict);
            });
        }
    }
}
