namespace AeroFlow.Options
{
    /// <summary>Business rules, bound from the "AeroFlow" section of appsettings.json.</summary>
    public class AeroFlowOptions
    {
        public const string SectionName = "AeroFlow";
        /// <summary>Blocking is only allowed when departure is more than this many days away (PDF: two weeks).</summary>
        public int BlockingMinimumDays { get; set; } = 14;
        /// <summary>Reminder is sent this many days before departure (PDF: three weeks).</summary>
        public int ReminderDaysBeforeDeparture { get; set; } = 21;
        /// <summary>Airline policy: furthest departure date that may be searched or booked.</summary>
        public int MaxAdvanceBookingDays { get; set; } = 60;
        public int MinimumLayoverMinutes { get; set; } = 90;
        public int MaximumLayoverMinutes { get; set; } = 1440;
        public int MaxLegs { get; set; } = 3;
        public int MaxPassengersPerBooking { get; set; } = 9;
        public string Currency { get; set; } = "USD";
        public decimal ChildFareFactor { get; set; } = 0.75m;
        public decimal SeniorFareFactor { get; set; } = 0.90m;
        /// <summary>Flexible pricing: multiplier applied depending on how early the ticket is bought.</summary>
        public List<PricingTier> PricingTiers { get; set; } = new();   // filled from appsettings.json (avoids duplicate entries when binding)
        /// <summary>Cancellation refund table: first rule whose MinDaysBeforeDeparture is met applies.</summary>
        public List<RefundRule> RefundRules { get; set; } = new();   // filled from appsettings.json
        public int ScheduleHorizonDays { get; set; } = 60;
    }

    public class PricingTier
    {
        public int MinDaysBeforeDeparture { get; set; }
        public decimal Multiplier { get; set; }
        public string Label { get; set; } = "";
    }

    public class RefundRule
    {
        public int MinDaysBeforeDeparture { get; set; }
        public int RefundPercent { get; set; }
    }

    /// <summary>Simulated payment behaviour. No real gateway is ever contacted.</summary>
    public class PaymentOptions
    {
        public const string SectionName = "Payment";
        /// <summary>A card ending with this value always fails (lets you demo a failed payment).</summary>
        public string FailingCardLast4 { get; set; } = "0002";
    }

    public class EmailOptions
    {
        public const string SectionName = "Email";
        /// <summary>When Host is empty the console/log fallback is used.</summary>
        public string? Host { get; set; }
        public int Port { get; set; } = 587;
        public string? Username { get; set; }
        public string? Password { get; set; }
        public bool EnableSsl { get; set; } = true;
        public string FromAddress { get; set; } = "no-reply@aeroflow.local";
        public string FromName { get; set; } = "AeroFlow";
    }

    public class SeedOptions
    {
        public const string SectionName = "Seed";
        /// <summary>The one hard-coded account (Admin): always verified, never locked out, never asked for an OTP.</summary>
        public string AdminEmail { get; set; } = "admin@aeroflow.com";
        public string AdminPassword { get; set; } = "aeroflow123";
    }


}
