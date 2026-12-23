using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;
using Microsoft.AspNetCore.Identity;

namespace AeroFlow.Domain
{
    // ---------------------------------------------------------------------
    // User database (schema "usr")
    // ---------------------------------------------------------------------

    /// <summary>Identity user extended with the profile fields required by PDF section 8.</summary>
    public class ApplicationUser : IdentityUser
    {
        [Required, MaxLength(60)] public string FirstName { get; set; } = "";
        [Required, MaxLength(60)] public string LastName { get; set; } = "";
        [MaxLength(250)] public string? Address { get; set; }
        [MaxLength(20)] public string? Sex { get; set; }
        public int Age { get; set; }
        /// <summary>Card number encrypted with ASP.NET Core Data Protection. CVV is never stored.</summary>
        public string? EncryptedCardNumber { get; set; }
        [MaxLength(4)] public string? CardLast4 { get; set; }
        /// <summary>Sky Miles balance. Created at zero for every new user.</summary>
        public int SkyMiles { get; set; }
        public DateTime CreatedUtc { get; set; } = DateTime.UtcNow;
        [NotMapped] public string FullName => $"{FirstName} {LastName}".Trim();
    }

    public class SkyMilesTransaction
    {
        public long Id { get; set; }
        [Required] public string UserId { get; set; } = "";
        public ApplicationUser User { get; set; } = null!;
        public int BookingId { get; set; }
        public Booking Booking { get; set; } = null!;
        public SkyMilesTransactionType Type { get; set; }
        /// <summary>Signed miles actually applied to the balance.</summary>
        public int Miles { get; set; }
        public int BalanceAfter { get; set; }
        /// <summary>Unique key (e.g. EARN:12) that makes duplicate credits/deductions impossible.</summary>
        [Required, MaxLength(80)] public string IdempotencyKey { get; set; } = "";
        [MaxLength(250)] public string? Note { get; set; }
        public DateTime CreatedUtc { get; set; } = DateTime.UtcNow;
    }

    /// <summary>Audit trail of important staff actions.</summary>
    public class StaffActionLog
    {
        public long Id { get; set; }
        [Required] public string StaffUserId { get; set; } = "";
        [MaxLength(100)] public string StaffName { get; set; } = "";
        [Required, MaxLength(80)] public string Action { get; set; } = "";
        [MaxLength(500)] public string? Details { get; set; }
        public DateTime CreatedUtc { get; set; } = DateTime.UtcNow;
    }

    // ---------------------------------------------------------------------
    // Reservation database (schema "resv")
    // ---------------------------------------------------------------------

    /// <summary>Seat counts for one dated flight and one class. Guarded by a CHECK constraint.</summary>
    public class FlightSeatInventory
    {
        public int Id { get; set; }
        public int FlightScheduleId { get; set; }
        public FlightSchedule FlightSchedule { get; set; } = null!;
        public TravelClass TravelClass { get; set; }
        public int TotalSeats { get; set; }
        public int BlockedSeats { get; set; }
        public int SoldSeats { get; set; }
        [NotMapped] public int Available => TotalSeats - BlockedSeats - SoldSeats;
    }

    /// <summary>One booking = one journey (all connecting legs, and the return trip if round-trip).</summary>
    public class Booking
    {
        public int Id { get; set; }
        [Required] public string UserId { get; set; } = "";
        public ApplicationUser User { get; set; } = null!;
        public BookingStatus Status { get; set; }
        public TripType TripType { get; set; }
        public TravelClass TravelClass { get; set; }
        public bool SmokingPreference { get; set; }
        public int Adults { get; set; }
        public int Children { get; set; }
        public int Seniors { get; set; }
        public int PassengerCount => Adults + Children + Seniors;
        [MaxLength(20)] public string? BlockingNumber { get; set; }
        [MaxLength(20)] public string? ConfirmationNumber { get; set; }
        [Column(TypeName = "decimal(12,2)")] public decimal TotalAmount { get; set; }
        public double TotalDistanceKm { get; set; }
        /// <summary>Blocks expire 14 days before departure.</summary>
        public DateTime? BlockExpiresUtc { get; set; }
        public DateTime FirstDepartureUtc { get; set; }
        public ReminderStatus ReminderStatus { get; set; }
        public DateTime? ReminderSentUtc { get; set; }
        public DateTime CreatedUtc { get; set; } = DateTime.UtcNow;
        public DateTime? ConfirmedUtc { get; set; }
        public DateTime? CancelledUtc { get; set; }
        /// <summary>Set when a clerk created the booking on the customer's behalf.</summary>
        [MaxLength(100)] public string? CreatedByStaff { get; set; }
        [Timestamp] public byte[]? RowVersion { get; set; }
        public List<BookingSegment> Segments { get; set; } = new();
        public List<BookingPassenger> BookingPassengers { get; set; } = new();
        public List<PaymentTransaction> Payments { get; set; } = new();
        public List<Cancellation> Cancellations { get; set; } = new();
        public List<RescheduleHistory> Reschedules { get; set; } = new();
        public List<BookingStatusHistory> StatusHistory { get; set; } = new();
    }

    public class BookingSegment
    {
        public int Id { get; set; }
        public int BookingId { get; set; }
        public Booking Booking { get; set; } = null!;
        public int FlightScheduleId { get; set; }
        public FlightSchedule FlightSchedule { get; set; } = null!;
        public SegmentDirection Direction { get; set; }
        /// <summary>Order inside the whole booking (onward legs first, then return legs).</summary>
        public int Sequence { get; set; }
        [Column(TypeName = "decimal(12,2)")] public decimal Price { get; set; }
        public double DistanceKm { get; set; }
        /// <summary>False once the segment was replaced by a reschedule or released by cancellation.</summary>
        public bool IsActive { get; set; } = true;
        /// <summary>Departure/arrival at the time of booking, used to highlight later timing changes.</summary>
        public DateTime BookedDepartureUtc { get; set; }
        public DateTime BookedArrivalUtc { get; set; }
    }

    public class Passenger
    {
        public int Id { get; set; }
        [Required, MaxLength(60)] public string FirstName { get; set; } = "";
        [Required, MaxLength(60)] public string LastName { get; set; } = "";
        public PassengerType Type { get; set; }
    }

    public class BookingPassenger
    {
        public int BookingId { get; set; }
        public Booking Booking { get; set; } = null!;
        public int PassengerId { get; set; }
        public Passenger Passenger { get; set; } = null!;
    }

    public class PaymentTransaction
    {
        public int Id { get; set; }
        /// <summary>Null for a failed attempt that never produced a booking.</summary>
        public int? BookingId { get; set; }
        public Booking? Booking { get; set; }
        [MaxLength(450)] public string? UserId { get; set; }
        public PaymentKind Kind { get; set; }
        public PaymentStatus Status { get; set; }
        [Column(TypeName = "decimal(12,2)")] public decimal Amount { get; set; }
        [Required, MaxLength(40)] public string Reference { get; set; } = "";
        [MaxLength(4)] public string? CardLast4 { get; set; }
        /// <summary>Always true: no real money is moved by this system.</summary>
        public bool IsSimulated { get; set; } = true;
        [MaxLength(250)] public string? Message { get; set; }
        public DateTime CreatedUtc { get; set; } = DateTime.UtcNow;
    }

    public class Cancellation
    {
        public int Id { get; set; }
        public int BookingId { get; set; }
        public Booking Booking { get; set; } = null!;
        [Required, MaxLength(20)] public string CancellationNumber { get; set; } = "";
        public bool WasConfirmed { get; set; }
        public int RefundPercent { get; set; }
        [Column(TypeName = "decimal(12,2)")] public decimal RefundAmount { get; set; }
        public int MilesDeducted { get; set; }
        [MaxLength(100)] public string? CancelledBy { get; set; }
        public DateTime CreatedUtc { get; set; } = DateTime.UtcNow;
        public List<RefundTransaction> Refunds { get; set; } = new();
    }

    public class RefundTransaction
    {
        public int Id { get; set; }
        public int BookingId { get; set; }
        public Booking Booking { get; set; } = null!;
        public int? CancellationId { get; set; }
        public Cancellation? Cancellation { get; set; }
        public RefundKind Kind { get; set; }
        public RefundStatus Status { get; set; }
        [Column(TypeName = "decimal(12,2)")] public decimal Amount { get; set; }
        [Required, MaxLength(40)] public string Reference { get; set; } = "";
        public bool IsSimulated { get; set; } = true;
        [MaxLength(250)] public string? Message { get; set; }
        public DateTime CreatedUtc { get; set; } = DateTime.UtcNow;
    }

    public class RescheduleHistory
    {
        public int Id { get; set; }
        public int BookingId { get; set; }
        public Booking Booking { get; set; } = null!;
        [MaxLength(20)] public string? OldConfirmationNumber { get; set; }
        [MaxLength(20)] public string? NewConfirmationNumber { get; set; }
        /// <summary>Human-readable snapshot of the itinerary that was replaced.</summary>
        [MaxLength(1000)] public string OldItinerary { get; set; } = "";
        [MaxLength(1000)] public string NewItinerary { get; set; } = "";
        [Column(TypeName = "decimal(12,2)")] public decimal OldAmount { get; set; }
        [Column(TypeName = "decimal(12,2)")] public decimal NewAmount { get; set; }
        /// <summary>Positive = customer charged extra, negative = credited back.</summary>
        [Column(TypeName = "decimal(12,2)")] public decimal FareDifference { get; set; }
        [MaxLength(100)] public string? PerformedBy { get; set; }
        public DateTime CreatedUtc { get; set; } = DateTime.UtcNow;
    }

    public class BookingStatusHistory
    {
        public int Id { get; set; }
        public int BookingId { get; set; }
        public Booking Booking { get; set; } = null!;
        public BookingStatus Status { get; set; }
        [MaxLength(250)] public string? Note { get; set; }
        [MaxLength(100)] public string? ChangedBy { get; set; }
        public DateTime CreatedUtc { get; set; } = DateTime.UtcNow;
    }
}
