using System.Text.Json;

namespace AeroFlow.Infrastructure
{
    /// <summary>Serialises dashboard data to camelCase JSON for the page scripts (HTML-safe encoding).</summary>
    public static class Js
    {
        private static readonly JsonSerializerOptions Opts = new() { PropertyNamingPolicy = JsonNamingPolicy.CamelCase };
        public static string Json(object o) => JsonSerializer.Serialize(o, Opts);
    }
}
