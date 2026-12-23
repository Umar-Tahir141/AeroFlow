using System.Net;

namespace AeroFlow.Services
{
    /// <summary>Branded HTML email building blocks (inline CSS so mail clients render them correctly).</summary>
    public static class EmailTemplates
    {
        /// <summary>Wraps inner HTML (or plain text) in the AeroFlow shell.</summary>
        public static string Shell(string title, string body)
        {
            var inner = body.TrimStart().StartsWith("<") ? body : WebUtility.HtmlEncode(body).Replace("\n", "<br>");
            return $@"<div style=""background:#f3f6fb;padding:24px;font-family:Segoe UI,Arial,sans-serif;color:#0f2a4a"">
  <div style=""max-width:560px;margin:auto;background:#fff;border-radius:14px;overflow:hidden;border:1px solid #e1e8f2"">
    <div style=""background:#0b2447;color:#fff;padding:18px 24px;font-size:20px;font-weight:700"">✈ AeroFlow <span style=""font-weight:400;font-size:12px;opacity:.7"">Airline Booking System</span></div>
    <div style=""padding:24px;line-height:1.55"">
      <h2 style=""margin:0 0 12px;font-size:18px"">{WebUtility.HtmlEncode(title)}</h2>
      {inner}
    </div>
    <div style=""padding:14px 24px;background:#f8fafc;color:#6b7a90;font-size:12px"">This is an automated message from AeroFlow. Payments in AeroFlow are simulated; no real money is moved.</div>
  </div>
</div>";
        }

        public static string Otp(string name, string code, string purpose, int minutes) =>
            $@"<p>Hello {WebUtility.HtmlEncode(name)},</p>
<p>Your one-time code to {WebUtility.HtmlEncode(purpose)} is:</p>
<div style=""font-size:34px;letter-spacing:10px;font-weight:800;background:#eef4ff;color:#0b5fff;text-align:center;border-radius:10px;padding:14px 0;margin:14px 0"">{code}</div>
<p style=""color:#6b7a90;font-size:13px"">The code expires in about {minutes} minutes. If you did not request it, you can ignore this email.</p>";

        public static string Alert(string name, string message) =>
            $"<p>Hello {WebUtility.HtmlEncode(name)},</p><p>{WebUtility.HtmlEncode(message)}</p><p style=\"color:#6b7a90;font-size:13px\">Sign in to your AeroFlow account to see the full details.</p>";
    }
}
