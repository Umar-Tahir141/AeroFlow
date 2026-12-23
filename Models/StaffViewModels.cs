using AeroFlow.Domain;

namespace AeroFlow.Models
{
    public record SelectItem(int Id, string Text);

    public class ScheduleRow
    {
        public int Id { get; set; } public string FlightNumber { get; set; } = ""; public string Origin { get; set; } = ""; public string Destination { get; set; } = "";
        public DateTime DepLocal { get; set; } public DateTime ArrLocal { get; set; } public string Aircraft { get; set; } = "";
        public string Status { get; set; } = ""; public int Sold { get; set; } public int Total { get; set; } public bool TimingChanged { get; set; }
    }
    public class StaffScheduleVm
    {
        public List<ScheduleRow> Rows { get; set; } = new();
        public List<SelectItem> Routes { get; set; } = new(); public List<SelectItem> Airlines { get; set; } = new(); public List<SelectItem> Aircraft { get; set; } = new();
        public string? Q { get; set; } public DateTime? Date { get; set; } public bool IsAdmin { get; set; }
    }
    public class AirportRow { public int Id { get; set; } public string Iata { get; set; } = ""; public string City { get; set; } = ""; public string Name { get; set; } = ""; public string Tz { get; set; } = ""; public bool Active { get; set; } }
    public class RouteRow { public string Route { get; set; } = ""; public double Km { get; set; } public bool Active { get; set; } }
    public class StaffRoutesVm
    {
        public List<AirportRow> Airports { get; set; } = new(); public List<SelectItem> Cities { get; set; } = new();
        public List<SelectItem> AirportChoices { get; set; } = new(); public List<RouteRow> Routes { get; set; } = new(); public bool IsAdmin { get; set; }
    }
    public class AircraftRow { public int Id { get; set; } public string Registration { get; set; } = ""; public string Model { get; set; } = ""; public string Airline { get; set; } = ""; public int First { get; set; } public int Business { get; set; } public int Club { get; set; } public bool Active { get; set; } public int Utilization { get; set; } }
    public class StaffAircraftVm { public List<AircraftRow> Aircraft { get; set; } = new(); public List<SelectItem> Airlines { get; set; } = new(); public bool IsAdmin { get; set; } }
    public class FareRow { public int FlightId { get; set; } public string FlightNumber { get; set; } = ""; public string Route { get; set; } = ""; public decimal Club { get; set; } public decimal Business { get; set; } public decimal First { get; set; } }
    public class StaffPricingVm { public List<FareRow> Fares { get; set; } = new(); public List<RefundRuleRow> Rules { get; set; } = new(); public List<string> Tiers { get; set; } = new(); public bool IsAdmin { get; set; } }
    public class CustomerRow { public string Id { get; set; } = ""; public string Name { get; set; } = ""; public string Email { get; set; } = ""; public string UserName { get; set; } = ""; public int Miles { get; set; } public string? CardLast4 { get; set; } public int Bookings { get; set; } }
    public class StaffCustomersVm { public string? Q { get; set; } public List<CustomerRow> Rows { get; set; } = new(); }
    public class StaffPaymentRow { public DateTime DateUtc { get; set; } public string Type { get; set; } = ""; public string Status { get; set; } = ""; public decimal Amount { get; set; } public string Reference { get; set; } = ""; public string BookingRef { get; set; } = ""; public bool IsRefund { get; set; } }
    public class CancellationRow { public string Number { get; set; } = ""; public string BookingRef { get; set; } = ""; public string Type { get; set; } = ""; public int Percent { get; set; } public decimal Refund { get; set; } public int Miles { get; set; } public string By { get; set; } = ""; public DateTime DateUtc { get; set; } }
    public class RescheduleRow { public string OldNumber { get; set; } = ""; public string NewNumber { get; set; } = ""; public decimal Difference { get; set; } public string By { get; set; } = ""; public DateTime DateUtc { get; set; } public string Old { get; set; } = ""; public string New { get; set; } = ""; }
    public class StaffHistoryVm { public List<CancellationRow> Cancellations { get; set; } = new(); public List<RescheduleRow> Reschedules { get; set; } = new(); public List<StaffPaymentRow> Payments { get; set; } = new(); }
    public class AuditRow { public DateTime DateUtc { get; set; } public string Staff { get; set; } = ""; public string Action { get; set; } = ""; public string? Details { get; set; } }
    public class StaffReservationsVm { public string? Q { get; set; } public List<TripViewModel> Rows { get; set; } = new(); }
    public class StaffNewBookingVm
    {
        public string? CustomerEmail { get; set; }
        public FlightSearchViewModel Search { get; set; } = new();
        public FlightResultsViewModel? Results { get; set; }
        public List<PassengerInput> Passengers { get; set; } = new();
        public string Mode { get; set; } = "purchase";
        public string? Error { get; set; }
    }
}
