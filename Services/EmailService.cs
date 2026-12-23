using System.Net;
using System.Net.Mail;
using AeroFlow.Options;
using Microsoft.Extensions.Options;

namespace AeroFlow.Services
{
    public interface IAppEmailSender
    {
        /// <summary>Returns true when the message was handed to the SMTP server (or logged by the console fallback).</summary>
        Task<bool> SendAsync(string to, string subject, string body, CancellationToken ct = default);
    }

    /// <summary>
    /// Sends branded HTML mail through SMTP (Brevo relay settings in the "Email" section).
    /// If Email:Host is empty the message is written to the log instead, so the app still works offline.
    /// </summary>
    public class EmailService : IAppEmailSender
    {
        private readonly EmailOptions _o;
        private readonly ILogger<EmailService> _log;
        public EmailService(IOptions<EmailOptions> o, ILogger<EmailService> log) { _o = o.Value; _log = log; }

        public async Task<bool> SendAsync(string to, string subject, string body, CancellationToken ct = default)
        {
            if (string.IsNullOrWhiteSpace(_o.Host))
            {
                _log.LogInformation("[EMAIL - console fallback] To: {To} | Subject: {Subject}\n{Body}", to, subject, body);
                return true;
            }
            try
            {
                using var client = new SmtpClient(_o.Host, _o.Port) { EnableSsl = _o.EnableSsl, DeliveryMethod = SmtpDeliveryMethod.Network };
                if (!string.IsNullOrWhiteSpace(_o.Username)) client.Credentials = new NetworkCredential(_o.Username, _o.Password);
                using var msg = new MailMessage(new MailAddress(_o.FromAddress, _o.FromName), new MailAddress(to))
                {
                    Subject = subject, IsBodyHtml = true, Body = EmailTemplates.Shell(subject, body)
                };
                await client.SendMailAsync(msg, ct);
                return true;
            }
            catch (Exception ex)
            {
                // Email problems must never break a booking; log and report failure to the caller.
                _log.LogError(ex, "Email to {To} failed", to);
                return false;
            }
        }
    }
}
