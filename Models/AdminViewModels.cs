using System.ComponentModel.DataAnnotations;
using AeroFlow.Options;

namespace AeroFlow.Models
{
    /// <summary>System-wide settings the admin can change at run time.</summary>
    public class SettingsForm
    {
        [Range(1, 60, ErrorMessage = "Blocking window must be 1-60 days")] public int BlockingMinimumDays { get; set; }
        [Range(1, 120, ErrorMessage = "Reminder must be 1-120 days before departure")] public int ReminderDaysBeforeDeparture { get; set; }
        [Range(14, 365, ErrorMessage = "Maximum advance booking must be 14-365 days")] public int MaxAdvanceBookingDays { get; set; }
        [Range(30, 720, ErrorMessage = "Minimum layover must be 30-720 minutes")] public int MinimumLayoverMinutes { get; set; }
        [Range(1, 9, ErrorMessage = "Passengers per booking must be 1-9")] public int MaxPassengersPerBooking { get; set; }
        [Range(0.1, 1.0, ErrorMessage = "Child fare factor must be between 0.1 and 1.0")] public decimal ChildFareFactor { get; set; }
        [Range(0.1, 1.0, ErrorMessage = "Senior fare factor must be between 0.1 and 1.0")] public decimal SeniorFareFactor { get; set; }
    }

    public class AdminConfigVm
    {
        public List<RefundRule> RefundRules { get; set; } = new();
        public List<PricingTier> Tiers { get; set; } = new();
        public SettingsForm Settings { get; set; } = new();
    }

    public class StaffAccountRow
    {
        public string Id { get; set; } = ""; public string UserName { get; set; } = ""; public string Email { get; set; } = "";
        public string FirstName { get; set; } = ""; public string LastName { get; set; } = ""; public string Phone { get; set; } = ""; public string Address { get; set; } = "";
        public string Role { get; set; } = ""; public bool Active { get; set; } = true; public bool IsProtected { get; set; }
    }
    public class StaffAccountsVm { public List<StaffAccountRow> Rows { get; set; } = new(); }

    public class StaffAuditVm
    {
        public List<AuditRow> Rows { get; set; } = new();
        public string? Staff { get; set; } public string? Action { get; set; } public DateTime? From { get; set; } public DateTime? To { get; set; }
        public List<string> Staffs { get; set; } = new(); public List<string> Actions { get; set; } = new();
    }
}
