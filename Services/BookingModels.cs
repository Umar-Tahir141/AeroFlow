using AeroFlow.Domain;
using AeroFlow.Models;

namespace AeroFlow.Services
{
    public enum BookingMode { Block = 1, Purchase = 2 }

    public class CreateBookingRequest
    {
        public string UserId { get; set; } = "";
        public string OnwardKey { get; set; } = "";
        public string? ReturnKey { get; set; }
        public TravelClass TravelClass { get; set; }
        public int Adults { get; set; }
        public int Children { get; set; }
        public int Seniors { get; set; }
        public bool Smoking { get; set; }
        public List<PassengerInput> Passengers { get; set; } = new();
        public BookingMode Mode { get; set; }
        /// <summary>Seats chosen on the seat map, as "scheduleId:passengerIndex:seatId". Empty = automatic.</summary>
        public List<string> SeatPicks { get; set; } = new();
        /// <summary>Set when a clerk books on behalf of a customer.</summary>
        public string? StaffName { get; set; }
    }

    /// <summary>Uniform result object so controllers never need try/catch for business errors.</summary>
    public class ServiceResult<T>
    {
        public bool Success { get; init; }
        public string? Error { get; init; }
        public T? Value { get; init; }
        public static ServiceResult<T> Ok(T v) => new() { Success = true, Value = v };
        public static ServiceResult<T> Fail(string e) => new() { Success = false, Error = e };
    }

    public class BookingOutcome
    {
        public int BookingId { get; set; }
        public string Reference { get; set; } = "";     // blocking or confirmation number
        public BookingStatus Status { get; set; }
        public string Message { get; set; } = "";
    }

    public class CancelPreview
    {
        public bool WasConfirmed { get; set; }
        public int RefundPercent { get; set; }
        public decimal RefundAmount { get; set; }
        public double DaysBeforeDeparture { get; set; }
    }
}
