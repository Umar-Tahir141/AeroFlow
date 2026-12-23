using System.Security.Cryptography;

namespace AeroFlow.Infrastructure
{
    /// <summary>Great-circle distance (haversine). Used for route distance, Sky Miles and nearest-city search.</summary>
    public static class GeoMath
    {
        public static double DistanceKm(double lat1, double lon1, double lat2, double lon2)
        {
            const double R = 6371.0088;
            double dLat = ToRad(lat2 - lat1), dLon = ToRad(lon2 - lon1);
            double a = Math.Sin(dLat / 2) * Math.Sin(dLat / 2) +
                       Math.Cos(ToRad(lat1)) * Math.Cos(ToRad(lat2)) * Math.Sin(dLon / 2) * Math.Sin(dLon / 2);
            return R * 2 * Math.Atan2(Math.Sqrt(a), Math.Sqrt(1 - a));
        }
        private static double ToRad(double d) => d * Math.PI / 180.0;
    }

    /// <summary>
    /// UTC is used internally; airport-local time is only for display.
    /// IANA ids work on Linux/macOS and on Windows (ICU). A Windows-id fallback is kept for older hosts.
    /// </summary>
    public static class TimeZoneHelper
    {
        private static readonly Dictionary<string, string> WindowsFallback = new(StringComparer.OrdinalIgnoreCase)
        {
            ["Asia/Karachi"] = "Pakistan Standard Time",
            ["Asia/Dubai"] = "Arabian Standard Time",
            ["Asia/Qatar"] = "Arab Standard Time",
            ["Asia/Riyadh"] = "Arab Standard Time",
            ["Europe/Istanbul"] = "Turkey Standard Time",
            ["Europe/London"] = "GMT Standard Time",
            ["UTC"] = "UTC"
        };

        public static TimeZoneInfo Find(string id)
        {
            try { return TimeZoneInfo.FindSystemTimeZoneById(id); }
            catch (TimeZoneNotFoundException)
            {
                if (WindowsFallback.TryGetValue(id, out var win)) return TimeZoneInfo.FindSystemTimeZoneById(win);
                throw;
            }
        }

        public static DateTime ToLocal(DateTime utc, string tzId) =>
            TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(utc, DateTimeKind.Utc), Find(tzId));

        public static DateTime ToUtc(DateTime local, string tzId)
        {
            var tz = Find(tzId);
            var unspecified = DateTime.SpecifyKind(local, DateTimeKind.Unspecified);
            // Skip the non-existent hour in a DST gap rather than throwing.
            if (tz.IsInvalidTime(unspecified)) unspecified = unspecified.AddHours(1);
            return TimeZoneInfo.ConvertTimeToUtc(unspecified, tz);
        }

        /// <summary>Short label such as "UTC+05:00" shown next to local times.</summary>
        public static string OffsetLabel(DateTime utc, string tzId)
        {
            var off = Find(tzId).GetUtcOffset(DateTime.SpecifyKind(utc, DateTimeKind.Utc));
            return $"UTC{(off < TimeSpan.Zero ? "-" : "+")}{off:hh\\:mm}";
        }
    }

    /// <summary>Cryptographically random, unambiguous reference numbers (no 0/O/1/I).</summary>
    public static class ReferenceNumber
    {
        private const string Alphabet = "ABCDEFGHJKLMNPQRSTUVWXYZ23456789";
        public static string Generate(string prefix, int length = 8)
        {
            var chars = new char[length];
            for (int i = 0; i < length; i++) chars[i] = Alphabet[RandomNumberGenerator.GetInt32(Alphabet.Length)];
            return $"{prefix}-{new string(chars)}";
        }
    }

    public static class DurationFormat
    {
        public static string Format(TimeSpan t) => $"{(int)t.TotalHours}h {t.Minutes:00}m";
    }
}
