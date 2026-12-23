namespace AeroFlow.Models
{
    /// <summary>One seat on the map. State: free | taken | mine | other (a cabin the passenger did not book).</summary>
    public class SeatCell
    {
        public int Id { get; set; }
        public int Row { get; set; }
        public string Letter { get; set; } = "";
        public string Class { get; set; } = "";
        public bool Smoking { get; set; }
        public string State { get; set; } = "free";
        /// <summary>Passenger name. Only filled for staff views.</summary>
        public string? Occupant { get; set; }
        public string Label => $"{Row}{Letter}";
    }

    public class SeatRowModel
    {
        public int Row { get; set; }
        /// <summary>True when row numbers jump (a cabin divider / exit row gap).</summary>
        public bool GapBefore { get; set; }
        public Dictionary<string, SeatCell> Cells { get; set; } = new();
    }

    public class SeatMapModel
    {
        public int ScheduleId { get; set; }
        public string FlightNumber { get; set; } = "";
        public string Route { get; set; } = "";
        public string Aircraft { get; set; } = "";
        public DateTime DepartureLocal { get; set; }
        /// <summary>The cabin the user may pick from (empty when the map is view-only).</summary>
        public string SelectableClass { get; set; } = "";
        public List<string> Letters { get; set; } = new();
        public List<SeatRowModel> Rows { get; set; } = new();
        public Dictionary<string, int> FreeByClass { get; set; } = new();
        public Dictionary<string, int> TotalByClass { get; set; } = new();
        /// <summary>Column letter that has the aisle on its left (D in an A-B-C | D-E-F layout), or "" for none.</summary>
        public string AisleBefore { get; set; } = "";
    }

    public class PaxSeat { public int PassengerId { get; set; } public string Name { get; set; } = ""; public int? SeatId { get; set; } public string? SeatLabel { get; set; } }

    public class SegmentSeatPanel
    {
        public int SegmentId { get; set; }
        public string Title { get; set; } = "";
        public SeatMapModel Map { get; set; } = new();
        public List<PaxSeat> Pax { get; set; } = new();
    }

    public class BookingSeatsViewModel
    {
        public string Reference { get; set; } = "";
        public string TravelClass { get; set; } = "";
        public string Status { get; set; } = "";
        public bool IsStaff { get; set; }
        public List<SegmentSeatPanel> Panels { get; set; } = new();
    }

    public class FlightSeatRow { public string Seat { get; set; } = ""; public string Class { get; set; } = ""; public string Passenger { get; set; } = ""; public string BookingRef { get; set; } = ""; }
    public class FlightSeatMapVm { public SeatMapModel Map { get; set; } = new(); public List<FlightSeatRow> Occupants { get; set; } = new(); }

    /// <summary>One seat in the admin seat-map editor.</summary>
    public class SeatEdit { public int Row { get; set; } public string Letter { get; set; } = ""; public string Class { get; set; } = "Club"; public bool Smoking { get; set; } }
    public class SeatMapSaveDto { public int AircraftId { get; set; } public List<SeatEdit> Seats { get; set; } = new(); }
    public class AircraftLayoutVm { public int AircraftId { get; set; } public string Registration { get; set; } = ""; public string Model { get; set; } = ""; public string Airline { get; set; } = ""; public List<SeatEdit> Seats { get; set; } = new(); }
}
