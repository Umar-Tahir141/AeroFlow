namespace AeroFlow.Models
{
    /// <summary>One chart series: parallel label/value lists (serialised to JSON for Chart.js).</summary>
    public class ChartData
    {
        public List<string> Labels { get; set; } = new();
        public List<decimal> Values { get; set; } = new();
    }

    /// <summary>An airport shown on the Leaflet map.</summary>
    public class MapPoint
    {
        public string Iata { get; set; } = "";
        public string City { get; set; } = "";
        public double Lat { get; set; }
        public double Lon { get; set; }
        /// <summary>origin | destination | hub</summary>
        public string Kind { get; set; } = "hub";
    }

    /// <summary>A route drawn between two map points (IATA codes).</summary>
    public class MapLine { public string From { get; set; } = ""; public string To { get; set; } = ""; }

    /// <summary>A place whose live weather is fetched in the browser from Open-Meteo.</summary>
    public class WeatherSpot { public string Name { get; set; } = ""; public string Iata { get; set; } = ""; public double Lat { get; set; } public double Lon { get; set; } }

    public class KpiItem { public string Label { get; set; } = ""; public string Value { get; set; } = ""; public string Hint { get; set; } = ""; public string Icon { get; set; } = "bi-graph-up"; }

    /// <summary>Everything a dashboard needs beyond the basic counters.</summary>
    public class DashboardInsights
    {
        public List<KpiItem> Kpis { get; set; } = new();
        /// <summary>Customer: spend per month. Staff: bookings per day.</summary>
        public ChartData Trend { get; set; } = new();
        /// <summary>Staff: net simulated revenue per day.</summary>
        public ChartData Revenue { get; set; } = new();
        public ChartData Status { get; set; } = new();
        /// <summary>Customer: top destinations. Staff: busiest routes.</summary>
        public ChartData Routes { get; set; } = new();
        /// <summary>Staff: bookings by travel class.</summary>
        public ChartData Classes { get; set; } = new();
        /// <summary>Customer: Sky Miles balance over time. Staff: seat load factor for the next 7 days.</summary>
        public ChartData Line { get; set; } = new();
        public List<MapPoint> Points { get; set; } = new();
        public List<MapLine> Lines { get; set; } = new();
        public List<WeatherSpot> Weather { get; set; } = new();
    }
}
