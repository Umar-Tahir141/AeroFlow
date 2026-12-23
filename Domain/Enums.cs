namespace AeroFlow.Domain
{
    /// <summary>Cabin classes offered by the airline (PDF section 10).</summary>
    public enum TravelClass { Club = 1, Business = 2, First = 3 }

    /// <summary>Passenger age category used for pricing and party counts.</summary>
    public enum PassengerType { Adult = 1, Child = 2, Senior = 3 }

    /// <summary>Life-cycle of a reservation.</summary>
    public enum BookingStatus { Blocked = 1, Confirmed = 2, Cancelled = 3, Expired = 4 }

    public enum TripType { OneWay = 1, RoundTrip = 2 }

    /// <summary>Direction of a segment inside a booking (onward or return journey).</summary>
    public enum SegmentDirection { Onward = 1, Return = 2 }

    public enum FlightScheduleStatus { Scheduled = 1, Delayed = 2, Cancelled = 3 }

    public enum PaymentStatus { Succeeded = 1, Failed = 2 }
    public enum PaymentKind { Purchase = 1, BlockConfirmation = 2, RescheduleCharge = 3 }

    public enum RefundStatus { Succeeded = 1, Failed = 2 }
    public enum RefundKind { Cancellation = 1, RescheduleCredit = 2 }

    public enum SkyMilesTransactionType { Earn = 1, Reverse = 2, Adjustment = 3 }

    public enum ReminderStatus { NotRequired = 0, Pending = 1, Sent = 2 }
}
