using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace AeroFlow.Domain
{
    // ---------------------------------------------------------------------
    // Flight Schedule database (SQL schema "sched")
    // ---------------------------------------------------------------------

    /// <summary>A city or town. Several cities may share a name (ambiguity handling).</summary>
    public class City
    {
        public int Id { get; set; }
        [Required, MaxLength(100)] public string Name { get; set; } = "";
        [Required, MaxLength(100)] public string Country { get; set; } = "";
        /// <summary>State / province used to qualify duplicate names, e.g. "Ontario".</summary>
        [MaxLength(100)] public string? Region { get; set; }
        public double Latitude { get; set; }
        public double Longitude { get; set; }
        public List<Airport> Airports { get; set; } = new();
        /// <summary>"London, United Kingdom" / "London, Ontario, Canada".</summary>
        [NotMapped] public string Qualified => string.IsNullOrWhiteSpace(Region) ? $"{Name}, {Country}" : $"{Name}, {Region}, {Country}";
    }

    public class Airport
    {
        public int Id { get; set; }
        [Required, StringLength(3, MinimumLength = 3)] public string IataCode { get; set; } = "";
        [Required, MaxLength(150)] public string Name { get; set; } = "";
        public int CityId { get; set; }
        public City City { get; set; } = null!;
        public double Latitude { get; set; }
        public double Longitude { get; set; }
        /// <summary>IANA time-zone id, e.g. Asia/Karachi. All stored times are UTC.</summary>
        [Required, MaxLength(64)] public string TimeZoneId { get; set; } = "UTC";
        public bool IsActive { get; set; } = true;
    }

    public class Airline
    {
        public int Id { get; set; }
        [Required, StringLength(2, MinimumLength = 2)] public string IataCode { get; set; } = "";
        [Required, MaxLength(100)] public string Name { get; set; } = "";
        public bool IsActive { get; set; } = true;
    }

    public class Aircraft
    {
        public int Id { get; set; }
        [Required, MaxLength(100)] public string Model { get; set; } = "";
        [Required, MaxLength(20)] public string Registration { get; set; } = "";
        public int AirlineId { get; set; }
        public Airline Airline { get; set; } = null!;
        public bool IsActive { get; set; } = true;
        public List<AircraftSeat> Seats { get; set; } = new();
    }

    /// <summary>A physical seat. Seat counts per class drive inventory totals.</summary>
    public class AircraftSeat
    {
        public int Id { get; set; }
        public int AircraftId { get; set; }
        public Aircraft Aircraft { get; set; } = null!;
        public int Row { get; set; }
        [Required, StringLength(1)] public string Letter { get; set; } = "A";
        public TravelClass TravelClass { get; set; }
        public bool IsSmokingSection { get; set; }
        [NotMapped] public string Label => $"{Row}{Letter}";
    }

    /// <summary>A city-pair service between two airports with great-circle distance.</summary>
    public class Route
    {
        public int Id { get; set; }
        public int OriginAirportId { get; set; }
        public Airport OriginAirport { get; set; } = null!;
        public int DestinationAirportId { get; set; }
        public Airport DestinationAirport { get; set; } = null!;
        public double DistanceKm { get; set; }
        public bool IsActive { get; set; } = true;
    }

    /// <summary>A recurring flight number on a route (e.g. AF101 LHE-DXB daily at 08:00 local).</summary>
    public class Flight
    {
        public int Id { get; set; }
        [Required, MaxLength(10)] public string FlightNumber { get; set; } = "";
        public int RouteId { get; set; }
        public Route Route { get; set; } = null!;
        public int AirlineId { get; set; }
        public Airline Airline { get; set; } = null!;
        public int AircraftId { get; set; }
        public Aircraft Aircraft { get; set; } = null!;
        /// <summary>Local departure time at the origin airport.</summary>
        public TimeSpan LocalDepartureTime { get; set; }
        /// <summary>Block time in minutes (true elapsed time, independent of time zones).</summary>
        public int DurationMinutes { get; set; }
        /// <summary>Bit mask: Sunday=1, Monday=2, ... Saturday=64. 127 = daily.</summary>
        public int OperatingDays { get; set; } = 127;
        public bool IsActive { get; set; } = true;
        public List<FlightFare> Fares { get; set; } = new();
    }

    /// <summary>One dated operation of a Flight. Times are UTC.</summary>
    public class FlightSchedule
    {
        public int Id { get; set; }
        public int FlightId { get; set; }
        public Flight Flight { get; set; } = null!;
        public DateTime DepartureUtc { get; set; }
        public DateTime ArrivalUtc { get; set; }
        /// <summary>Originally published times, kept so a later timing change can be highlighted.</summary>
        public DateTime OriginalDepartureUtc { get; set; }
        public DateTime OriginalArrivalUtc { get; set; }
        public FlightScheduleStatus Status { get; set; } = FlightScheduleStatus.Scheduled;
        public DateTime? TimingChangedUtc { get; set; }
        public List<FlightSeatInventory> Inventory { get; set; } = new();
        [Timestamp] public byte[]? RowVersion { get; set; }
    }

    /// <summary>Base fare per adult for a class on a flight number; dynamic pricing multiplies it.</summary>
    public class FlightFare
    {
        public int Id { get; set; }
        public int FlightId { get; set; }
        public Flight Flight { get; set; } = null!;
        public TravelClass TravelClass { get; set; }
        [Column(TypeName = "decimal(10,2)")] public decimal BaseFare { get; set; }
    }
}
