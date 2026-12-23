using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace AeroFlow.Domain
{
    /// <summary>The seat a passenger holds on one flight segment. The unique index (FlightScheduleId, AircraftSeatId) makes double-assigning a seat impossible.</summary>
    public class SeatAssignment
    {
        public int Id { get; set; }
        public int BookingSegmentId { get; set; }
        public BookingSegment BookingSegment { get; set; } = null!;
        public int PassengerId { get; set; }
        public Passenger Passenger { get; set; } = null!;
        public int FlightScheduleId { get; set; }
        public FlightSchedule FlightSchedule { get; set; } = null!;
        public int AircraftSeatId { get; set; }
        public AircraftSeat AircraftSeat { get; set; } = null!;
    }

    /// <summary>Admin-editable cancellation policy row: refund % when cancelling at least N days before departure.</summary>
    public class CancellationRule
    {
        public int Id { get; set; }
        public int MinDaysBeforeDeparture { get; set; }
        public int RefundPercent { get; set; }
    }

    /// <summary>Admin-editable flexible-pricing tier.</summary>
    public class PricingTierRule
    {
        public int Id { get; set; }
        public int MinDaysBeforeDeparture { get; set; }
        [Column(TypeName = "decimal(6,3)")] public decimal Multiplier { get; set; }
        [Required, MaxLength(50)] public string Label { get; set; } = "";
    }

    /// <summary>Admin-editable scalar settings (blocking days, reminder days, layover, ...).</summary>
    public class SystemSetting
    {
        [Key, MaxLength(100)] public string Key { get; set; } = "";
        [Required, MaxLength(500)] public string Value { get; set; } = "";
        public DateTime UpdatedUtc { get; set; } = DateTime.UtcNow;
        [MaxLength(100)] public string? UpdatedBy { get; set; }
    }
}
