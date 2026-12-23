using System;
using System.Collections.Generic;
using System.ComponentModel.DataAnnotations;
using System.Linq;
using AeroFlow.Options;
using AeroFlow.Services;
using Microsoft.Extensions.Options;

namespace AeroFlow.Models
{
    // =====================================================================
    // Shared display shapes (filled from the database by the services)
    // =====================================================================

    /// <summary>Airport/city suggestion for the origin/destination text boxes.</summary>
    public class AirportOption
    {
        public string Iata { get; set; } = "";
        public string City { get; set; } = "";
        public string Name { get; set; } = "";
        /// <summary>Value placed in the text box: "Lahore (LHE)".</summary>
        public string Value => $"{City} ({Iata})";
        public string Display => $"{City} ({Iata}) — {Name}";
    }

    /// <summary>One flight leg. Departure/Arrival are airport-LOCAL for display; *Utc are used for maths.</summary>
    public class FlightSegment
    {
        public int ScheduleId { get; set; }
        public string FlightNumber { get; set; } = "";
        public string FromIata { get; set; } = "";
        public string ToIata { get; set; } = "";
        public string FromCity { get; set; } = "";
        public string ToCity { get; set; } = "";
        public DateTime Departure { get; set; }
        public DateTime Arrival { get; set; }
        public DateTime DepartureUtc { get; set; }
        public DateTime ArrivalUtc { get; set; }
        public string DepartureZone { get; set; } = "";
        public string ArrivalZone { get; set; } = "";
        public string Aircraft { get; set; } = "";
        public string Airline { get; set; } = "";
        public string Status { get; set; } = "Scheduled";
        public int Available { get; set; }
        public double DistanceKm { get; set; }
        public TimeSpan Duration => ArrivalUtc - DepartureUtc;
    }

    public class FlightOption
    {
        /// <summary>Key made of the schedule ids, e.g. "12-340". Used to select a journey.</summary>
        public string Id { get; set; } = "";
        public List<FlightSegment> Segments { get; set; } = new();
        public bool IsDirect => Segments.Count == 1;
        public int Stops => Segments.Count - 1;
        /// <summary>True elapsed time, computed from UTC so time-zone changes are handled correctly.</summary>
        public TimeSpan Duration => Segments.Last().ArrivalUtc - Segments.First().DepartureUtc;
        public int AvailableSeats { get; set; }
        public string TravelClass { get; set; } = "";
        /// <summary>Total price for the whole travel party in the selected class.</summary>
        public decimal TotalPrice { get; set; }
        public decimal PricePerAdult { get; set; }
        public string PriceTier { get; set; } = "";
        public double TotalDistanceKm => Segments.Sum(s => s.DistanceKm);
        public string CancellationPolicy { get; set; } = "";
        public decimal? FareDifference { get; set; }
        /// <summary>Per-class fares/seats; filled by the flight-number lookup (PDF section 19).</summary>
        public List<ClassInfo> Classes { get; set; } = new();
        public bool TimingChanged { get; set; }
    }

    public class ClassInfo
    {
        public string Name { get; set; } = "";
        public decimal BaseFare { get; set; }
        public int Available { get; set; }
    }

    // =====================================================================
    // Flight search
    // =====================================================================
    public class FlightSearchViewModel : IValidatableObject
    {
        [Required(ErrorMessage = "Select a trip type")]
        public string TripType { get; set; } = "oneway"; // oneway | roundtrip

        [Required(ErrorMessage = "Origin is required. Type a city or airport code.")]
        public string? Origin { get; set; }

        [Required(ErrorMessage = "Destination is required. Type a city or airport code.")]
        public string? Destination { get; set; }

        /// <summary>Set once the user picked a city from an ambiguity / nearest-city list.</summary>
        public int? OriginCityId { get; set; }
        public int? DestinationCityId { get; set; }

        [Required(ErrorMessage = "Departure date is required")]
        [DataType(DataType.Date)]
        public DateTime? DepartureDate { get; set; } = DateTime.Today.AddDays(21);

        /// <summary>Optional end of a departure date range.</summary>
        [DataType(DataType.Date)]
        public DateTime? DepartureDateTo { get; set; }

        [DataType(DataType.Date)]
        public DateTime? ReturnDate { get; set; }

        [DataType(DataType.Date)]
        public DateTime? ReturnDateTo { get; set; }

        [Range(1, 9, ErrorMessage = "Between 1 and 9 adults are required")]
        public int Adults { get; set; } = 1;

        [Range(0, 9, ErrorMessage = "Children must be between 0 and 9")]
        public int Children { get; set; } = 0;

        [Range(0, 9, ErrorMessage = "Senior citizens must be between 0 and 9")]
        public int Seniors { get; set; } = 0;

        [Required]
        public string TravelClass { get; set; } = "Business";

        /// <summary>NonSmoking | Smoking</summary>
        public string SmokingPreference { get; set; } = "NonSmoking";

        /// <summary>price | duration</summary>
        public string Sort { get; set; } = "price";

        public List<AirportOption> AirportList { get; set; } = new();
        public List<string> ClassList { get; set; } = new() { "Club", "Business", "First" };

        public int TotalPassengers => Adults + Children + Seniors;
        public bool IsRoundTrip => TripType == "roundtrip";

        /// <summary>Cross-field validation. Each message says what is wrong and how to fix it (PDF section 10).</summary>
        public IEnumerable<ValidationResult> Validate(ValidationContext ctx)
        {
            var o = (ctx.GetService(typeof(IOptions<AeroFlowOptions>)) as IOptions<AeroFlowOptions>)?.Value ?? new AeroFlowOptions();
            var today = DateTime.Today;
            var max = today.AddDays(o.MaxAdvanceBookingDays);

            if (TotalPassengers > o.MaxPassengersPerBooking)
                yield return new ValidationResult($"A booking can carry at most {o.MaxPassengersPerBooking} passengers. Reduce the passenger counts.", new[] { nameof(Adults) });
            if (!new[] { "Club", "Business", "First" }.Contains(TravelClass))
                yield return new ValidationResult("Choose Club, Business or First class.", new[] { nameof(TravelClass) });

            if (DepartureDate.HasValue)
            {
                if (DepartureDate.Value.Date < today)
                    yield return new ValidationResult("The departure date is in the past. Choose today or a later date.", new[] { nameof(DepartureDate) });
                if (DepartureDate.Value.Date > max)
                    yield return new ValidationResult($"Flights can only be searched up to {o.MaxAdvanceBookingDays} days ahead (until {max:dd MMM yyyy}). Choose an earlier date.", new[] { nameof(DepartureDate) });
                if (DepartureDateTo.HasValue)
                {
                    if (DepartureDateTo.Value.Date < DepartureDate.Value.Date)
                        yield return new ValidationResult("The end of the date range cannot be earlier than the start date.", new[] { nameof(DepartureDateTo) });
                    else if (DepartureDateTo.Value.Date > max)
                        yield return new ValidationResult($"The date range cannot extend beyond {max:dd MMM yyyy}.", new[] { nameof(DepartureDateTo) });
                    else if ((DepartureDateTo.Value.Date - DepartureDate.Value.Date).TotalDays > 14)
                        yield return new ValidationResult("A date range can cover at most 15 days. Narrow the range.", new[] { nameof(DepartureDateTo) });
                }
            }

            if (IsRoundTrip)
            {
                if (!ReturnDate.HasValue)
                    yield return new ValidationResult("Round-trip needs a return date. Please enter one.", new[] { nameof(ReturnDate) });
                else
                {
                    var earliest = DepartureDate?.Date ?? today;
                    if (ReturnDate.Value.Date < earliest)
                        yield return new ValidationResult("The return date cannot be earlier than the onward departure date. Choose a later return date.", new[] { nameof(ReturnDate) });
                    if (ReturnDate.Value.Date > max)
                        yield return new ValidationResult($"The return date cannot be later than {max:dd MMM yyyy}.", new[] { nameof(ReturnDate) });
                    if (ReturnDateTo.HasValue && ReturnDateTo.Value.Date < ReturnDate.Value.Date)
                        yield return new ValidationResult("The end of the return date range cannot be earlier than its start.", new[] { nameof(ReturnDateTo) });
                    if (ReturnDateTo.HasValue && ReturnDateTo.Value.Date > max)
                        yield return new ValidationResult($"The return date range cannot extend beyond {max:dd MMM yyyy}.", new[] { nameof(ReturnDateTo) });
                }
            }
        }
    }

    public class FlightResultsViewModel
    {
        public FlightSearchViewModel Search { get; set; } = new();
        public List<FlightOption> OnwardFlights { get; set; } = new();
        public List<FlightOption>? ReturnFlights { get; set; } = null;
        public bool HasError { get; set; } = false;
        public string? ErrorMessage { get; set; }
        public string OriginLabel { get; set; } = "";
        public string DestinationLabel { get; set; } = "";
        /// <summary>Informational notes, e.g. connecting journeys were built because no direct service exists.</summary>
        public List<string> Notices { get; set; } = new();
    }

    /// <summary>Shown when a city name is ambiguous, not found or not serviced (PDF section 9).</summary>
    public class CityResolutionViewModel
    {
        public FlightSearchViewModel Search { get; set; } = new();
        public CityResolution Origin { get; set; } = new();
        public CityResolution Destination { get; set; } = new();
    }

    public class FlightLookupViewModel
    {
        [Required(ErrorMessage = "Flight number is required")]
        public string? FlightNumber { get; set; }

        [Required(ErrorMessage = "Travel date is required")]
        [DataType(DataType.Date)]
        public DateTime? TravelDate { get; set; } = DateTime.Today;

        public FlightOption? Result { get; set; }
        public bool Searched { get; set; } = false;
        public bool ChangedTimes { get; set; }
    }

    // =====================================================================
    // Accounts
    // =====================================================================
    public class LoginViewModel
    {
        [Required(ErrorMessage = "Enter your User ID or email")]
        public string? Login { get; set; }

        [Required(ErrorMessage = "Password is required")]
        [DataType(DataType.Password)]
        public string? Password { get; set; }

        public bool RememberMe { get; set; }
    }

    /// <summary>Registration fields required by PDF section 8.</summary>
    public class RegisterViewModel
    {
        [Required(ErrorMessage = "User ID is required")]
        [StringLength(30, MinimumLength = 4, ErrorMessage = "User ID must be 4-30 characters")]
        [RegularExpression(@"^[A-Za-z0-9._-]+$", ErrorMessage = "Use letters, digits, dot, dash or underscore only")]
        public string? UserName { get; set; }

        [Required(ErrorMessage = "First name is required"), MaxLength(60)]
        public string? FirstName { get; set; }

        [Required(ErrorMessage = "Last name is required"), MaxLength(60)]
        public string? LastName { get; set; }

        [Required(ErrorMessage = "Email is required")]
        [EmailAddress]
        public string? Email { get; set; }

        [Required(ErrorMessage = "Phone number is required")]
        [Phone]
        public string? Phone { get; set; }

        [Required(ErrorMessage = "Address is required"), MaxLength(250)]
        public string? Address { get; set; }

        [Required(ErrorMessage = "Select your sex")]
        public string? Sex { get; set; }

        [Range(12, 120, ErrorMessage = "Age must be between 12 and 120")]
        public int Age { get; set; } = 18;

        [Required(ErrorMessage = "A preferred credit card number is required")]
        [RegularExpression(@"^\d{4} ?\d{4} ?\d{4} ?\d{4}$", ErrorMessage = "Card number must be exactly 16 digits.")]
        [Display(Name = "Preferred credit card number")]
        public string? CardNumber { get; set; }

        [Required(ErrorMessage = "Password is required")]
        [DataType(DataType.Password)]
        [MinLength(8, ErrorMessage = "At least 8 characters")]
        public string? Password { get; set; }

        [Required]
        [DataType(DataType.Password)]
        [Compare("Password", ErrorMessage = "Passwords do not match")]
        public string? ConfirmPassword { get; set; }
    }

    public class ProfileViewModel
    {
        public string UserName { get; set; } = "";

        [Required(ErrorMessage = "First name is required"), MaxLength(60)]
        public string FirstName { get; set; } = "";

        [Required(ErrorMessage = "Last name is required"), MaxLength(60)]
        public string LastName { get; set; } = "";

        [Required, EmailAddress]
        public string Email { get; set; } = "";

        [Required, Phone]
        public string Phone { get; set; } = "";

        [Required(ErrorMessage = "Address is required"), MaxLength(250)]
        public string Address { get; set; } = "";

        [Required(ErrorMessage = "Select your sex")]
        public string Sex { get; set; } = "";

        [Range(12, 120, ErrorMessage = "Age must be between 12 and 120")]
        public int Age { get; set; } = 18;

        /// <summary>Leave blank to keep the saved card. Only the last four digits are ever shown.</summary>
        [RegularExpression(@"^\d{4} ?\d{4} ?\d{4} ?\d{4}$", ErrorMessage = "Card number must be exactly 16 digits.")]
        [Display(Name = "New preferred credit card number")]
        public string? NewCardNumber { get; set; }

        public string? CardLast4 { get; set; }
        public int SkyMiles { get; set; }
        public string MembershipTier => SkyMiles >= 50000 ? "Platinum" : SkyMiles >= 20000 ? "Gold" : SkyMiles >= 5000 ? "Silver" : "Blue";
        public string FullName => $"{FirstName} {LastName}".Trim();
    }

    // =====================================================================
    // Reservation
    // =====================================================================
    public class PassengerInput
    {
        [Required(ErrorMessage = "First name is required"), MaxLength(60)]
        public string FirstName { get; set; } = "";
        [Required(ErrorMessage = "Last name is required"), MaxLength(60)]
        public string LastName { get; set; } = "";
        /// <summary>Adult | Child | Senior</summary>
        public string Type { get; set; } = "Adult";
    }

    public class ReservationViewModel
    {
        public FlightOption Flight { get; set; } = new();
        public FlightOption? ReturnFlight { get; set; }
        public string OnwardKey { get; set; } = "";
        public string? ReturnKey { get; set; }
        public string TravelClass { get; set; } = "Business";
        public int Adults { get; set; } = 1;
        public int Children { get; set; }
        public int Seniors { get; set; }
        public string SmokingPreference { get; set; } = "NonSmoking";
        public List<PassengerInput> Passengers { get; set; } = new();
        public string Mode { get; set; } = "purchase"; // block | purchase
        public decimal TotalPrice { get; set; }
        public string PriceTier { get; set; } = "";
        public bool CanBlock { get; set; }
        public string? BlockMessage { get; set; }
        public DateTime? BlockExpiresLocal { get; set; }
        public string? CardLast4 { get; set; }
        public string CancellationPolicy { get; set; } = "";
        public List<RefundRuleRow> RefundRules { get; set; } = new();
        public string? ErrorMessage { get; set; }
        /// <summary>One seat map per flight leg (onward then return).</summary>
        public List<SeatMapModel> SeatMaps { get; set; } = new();
        public List<string> SeatPicks { get; set; } = new();
    }

    public class RefundRuleRow { public string Range { get; set; } = ""; public int Percent { get; set; } }

    public class TripViewModel
    {
        public string BookingRef { get; set; } = "";
        public string FlightNumber { get; set; } = "";
        public string Route { get; set; } = "";
        public DateTime TravelDate { get; set; }
        public string Status { get; set; } = ""; // Confirmed, Blocked, Cancelled, Expired
        public string TravelClass { get; set; } = "";
        public decimal Amount { get; set; }
        public string CustomerName { get; set; } = "";

        // A blocked seat only has a "blocking number" until it is paid for and becomes a
        // confirmed "confirmation number"; a cancelled ticket keeps whichever it last had.
        public string RefLabel => Status switch
        {
            "Blocked" => "Blocking Number",
            "Confirmed" => "Confirmation Number",
            _ => "Booking Reference"
        };

        // ----- Schedule change notice (set when a flight's times moved after booking) -----
        public bool ScheduleChanged { get; set; } = false;
        public DateTime? PreviousDeparture { get; set; }
        public DateTime? PreviousArrival { get; set; }
        public DateTime? NewDeparture { get; set; }
        public DateTime? NewArrival { get; set; }
        public string? ChangedFlightNumber { get; set; }
    }

    public class PaymentLine
    {
        public string Kind { get; set; } = "";
        public string Status { get; set; } = "";
        public decimal Amount { get; set; }
        public string Reference { get; set; } = "";
        public DateTime DateUtc { get; set; }
        public bool IsRefund { get; set; }
    }

    public class BookingDetailsViewModel
    {
        public TripViewModel Trip { get; set; } = new();
        public int BookingId { get; set; }
        public List<string> Passengers { get; set; } = new();
        public string PassengerName => string.Join(", ", Passengers);
        public List<FlightSegment> Segments { get; set; } = new();
        public string Aircraft { get; set; } = "";
        public string CardLast4 { get; set; } = "";
        public string PaymentMethod { get; set; } = "";
        public decimal BaseFare { get; set; }
        public string SmokingPreference { get; set; } = "";
        public string CancellationPolicy { get; set; } = "";
        public List<RefundRuleRow> RefundRules { get; set; } = new();
        public List<PaymentLine> Payments { get; set; } = new();
        public List<string> History { get; set; } = new();
        public string? BlockingNumber { get; set; }
        public string? ConfirmationNumber { get; set; }
        public string? CancellationNumber { get; set; }
        public DateTime? BlockExpiresLocal { get; set; }
        public string? ReminderText { get; set; }
        public bool IsRoundTrip { get; set; }
        public string OriginIata { get; set; } = "";
        public string DestinationIata { get; set; } = "";
        public int SkyMilesEarned { get; set; }
        /// <summary>"AF101: Ahmed Raza 12A" lines, one per passenger per flight.</summary>
        public List<string> SeatLines { get; set; } = new();

        // Refund preview for the Manage page
        public int RefundPercent { get; set; }
        public decimal RefundAmount { get; set; }
        public bool CanCancel { get; set; }
        public bool CanReschedule { get; set; }
        public bool CanConfirmBlock { get; set; }
        public string? RescheduleBlockedReason { get; set; }
        public DateTime OnwardDate { get; set; }
        public DateTime? ReturnDate { get; set; }
        public string? Message { get; set; }
    }

    public class RescheduleSearchViewModel
    {
        public BookingDetailsViewModel Booking { get; set; } = new();
        public DateTime NewDepartureDate { get; set; }
        public DateTime? NewReturnDate { get; set; }
        public List<FlightOption> OnwardFlights { get; set; } = new();
        public List<FlightOption>? ReturnFlights { get; set; }
        public string? ErrorMessage { get; set; }
    }

    public class CustomerDashboardViewModel
    {
        public ProfileViewModel Profile { get; set; } = new();
        public List<TripViewModel> UpcomingTrips { get; set; } = new();
        public int BlockedCount { get; set; }
        public int ConfirmedCount { get; set; }
        public DashboardInsights Insights { get; set; } = new();
    }

    public class FlightStatusViewModel
    {
        [Required(ErrorMessage = "Booking or confirmation number is required")]
        public string? ConfirmationNumber { get; set; }
        public TripViewModel? Result { get; set; }
        public bool Searched { get; set; } = false;
    }

    public class ContactViewModel
    {
        [Required(ErrorMessage = "Name is required")]
        public string? FullName { get; set; }
        [Required(ErrorMessage = "Email is required"), EmailAddress]
        public string? Email { get; set; }
        [Required(ErrorMessage = "Subject is required")]
        public string? Subject { get; set; }
        [Required(ErrorMessage = "Message is required"), MinLength(10, ErrorMessage = "Please add a bit more detail")]
        public string? Message { get; set; }
    }

    public class DestinationCard
    {
        public string City { get; set; } = "";
        public string Iata { get; set; } = "";
        public decimal FromPrice { get; set; }
        public string Tagline { get; set; } = "";
        public string ImageFile { get; set; } = "";
    }

    // =====================================================================
    // Staff
    // =====================================================================
    public class StaffDashboardViewModel
    {
        public int TodaysFlights { get; set; }
        public int ActiveReservations { get; set; }
        public int BlockedTickets { get; set; }
        public decimal RevenueToday { get; set; }
        public int PendingCancellations { get; set; }
        public List<DepartureRow> Departures { get; set; } = new();
        public DashboardInsights Insights { get; set; } = new();
    }

    public class DepartureRow
    {
        public string FlightNumber { get; set; } = "";
        public string Route { get; set; } = "";
        public DateTime DepartureLocal { get; set; }
        public int Sold { get; set; }
        public int Total { get; set; }
        public string Status { get; set; } = "";
    }
}
