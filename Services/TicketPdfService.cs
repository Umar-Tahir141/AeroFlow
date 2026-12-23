using AeroFlow.Models;

namespace AeroFlow.Services
{
    public class TicketFile { public byte[] Bytes { get; set; } = Array.Empty<byte>(); public string FileName { get; set; } = "ticket.pdf"; }

    public interface ITicketPdfService
    {
        /// <summary>Builds the e-ticket PDF for a CONFIRMED booking the user owns (staff may open any booking).</summary>
        Task<ServiceResult<TicketFile>> BuildAsync(string userId, string reference, bool isStaff = false, CancellationToken ct = default);
    }

    /// <summary>Lays out the e-ticket with SimplePdf using the same data the booking-details page shows.</summary>
    public class TicketPdfService : ITicketPdfService
    {
        private readonly IBookingQueryService _query;
        public TicketPdfService(IBookingQueryService query) => _query = query;

        public async Task<ServiceResult<TicketFile>> BuildAsync(string userId, string reference, bool isStaff = false, CancellationToken ct = default)
        {
            var d = await _query.GetDetailsAsync(userId, reference, isStaff, ct);
            if (d == null) return ServiceResult<TicketFile>.Fail("Booking not found.");
            if (d.Trip.Status != "Confirmed") return ServiceResult<TicketFile>.Fail("Only confirmed tickets can be downloaded. Confirm your blocked ticket first.");

            var pdf = new SimplePdf();
            const double L = 40, R = 555;

            // ---- header band ----
            pdf.Rect(0, 0, SimplePdf.Width, 96, SimplePdf.Navy);
            pdf.Text(L, 28, "AeroFlow", 28, true, SimplePdf.White);
            pdf.Text(L, 62, "AIRLINE BOOKING SYSTEM", 8, false, new SimplePdf.Rgb(.7, .8, .95));
            pdf.TextRight(R, 30, "E-TICKET / ITINERARY", 14, true, SimplePdf.White);
            pdf.TextRight(R, 54, $"Confirmation {d.Trip.BookingRef}", 11, false, SimplePdf.White);

            // ---- summary strip ----
            double y = 116;
            pdf.Rect(L, y, R - L, 62, SimplePdf.Light);
            void Cell(double x, string label, string value)
            { pdf.Text(x, y + 12, label.ToUpperInvariant(), 7.5, true, SimplePdf.Grey); pdf.Text(x, y + 28, value, 12, true); }
            Cell(L + 14, "Confirmation no.", d.Trip.BookingRef);
            Cell(L + 150, "Status", d.Trip.Status);
            Cell(L + 250, "Cabin", $"{d.Trip.TravelClass} / {d.SmokingPreference}");
            Cell(L + 400, "Issued", DateTime.UtcNow.ToString("dd MMM yyyy") + " UTC");
            pdf.Text(L + 14, y + 46, $"Trip: {d.Trip.Route}   |   {(d.IsRoundTrip ? "Round trip" : "One way")}", 9, false, SimplePdf.Grey);

            // ---- passengers ----
            y += 84;
            pdf.Text(L, y, "PASSENGERS", 9, true, SimplePdf.Blue);
            pdf.Line(L, y + 14, R, y + 14, SimplePdf.Border);
            y += 22;
            int idx = 1;
            foreach (var p in d.Passengers) { pdf.Text(L + 4, y, $"{idx++}. {p}", 11); y += 17; }

            if (d.SeatLines.Any())
            {
                y += 6; pdf.Text(L, y, "SEATS", 9, true, SimplePdf.Blue); pdf.Line(L, y + 14, R, y + 14, SimplePdf.Border); y += 22;
                foreach (var line in d.SeatLines) { if (y > 760) { pdf.NewPage(); y = 50; } pdf.Text(L + 4, y, line, 10); y += 15; }
            }

            // ---- flights ----
            y += 10;
            pdf.Text(L, y, "FLIGHTS (all times are airport-local)", 9, true, SimplePdf.Blue);
            pdf.Line(L, y + 14, R, y + 14, SimplePdf.Border);
            y += 24;
            int leg = 1;
            foreach (var s in d.Segments)
            {
                if (y + 92 > 760) { pdf.NewPage(); y = 50; }
                pdf.Rect(L, y, R - L, 82, SimplePdf.White);
                pdf.Box(L, y, R - L, 82, SimplePdf.Border);
                pdf.Rect(L, y, 6, 82, SimplePdf.Blue);
                pdf.Text(L + 18, y + 10, $"Flight {leg++}: {s.FlightNumber}", 10, true, SimplePdf.Grey);
                pdf.Text(L + 18, y + 26, $"{s.FromIata}  {s.FromCity}   ->   {s.ToIata}  {s.ToCity}", 14, true);
                pdf.Text(L + 18, y + 48, $"Departs: {s.Departure:ddd dd MMM yyyy  HH:mm}  ({s.DepartureZone})", 10);
                pdf.Text(L + 18, y + 62, $"Arrives:  {s.Arrival:ddd dd MMM yyyy  HH:mm}  ({s.ArrivalZone})", 10);
                pdf.TextRight(R - 12, y + 48, s.Airline, 9, false, SimplePdf.Grey);
                pdf.TextRight(R - 12, y + 62, s.Aircraft, 9, false, SimplePdf.Grey);
                y += 94;
            }

            // ---- payment ----
            if (y + 120 > 780) { pdf.NewPage(); y = 50; }
            y += 6;
            pdf.Text(L, y, "PAYMENT", 9, true, SimplePdf.Blue);
            pdf.Line(L, y + 14, R, y + 14, SimplePdf.Border);
            y += 24;
            pdf.Text(L + 4, y, "Total fare", 11); pdf.TextRight(R - 4, y - 2, $"${d.Trip.Amount:N2}", 15, true);
            y += 20;
            pdf.Text(L + 4, y, d.PaymentMethod, 9, false, SimplePdf.Grey);
            y += 14;
            pdf.Text(L + 4, y, $"Sky Miles for this booking: {d.SkyMilesEarned:N0}", 9, false, SimplePdf.Green);

            // ---- notes ----
            y += 34;
            pdf.Rect(L, y, R - L, 58, new SimplePdf.Rgb(1, .96, .88));
            pdf.Text(L + 12, y + 10, "DEMONSTRATION TICKET", 8.5, true, new SimplePdf.Rgb(.7, .38, 0));
            pdf.Text(L + 12, y + 25, "Payments in AeroFlow are simulated and no real money was transferred. This document is not valid for travel.", 8.5, false, SimplePdf.Ink);
            pdf.Text(L + 12, y + 38, "Fictional airlines and schedules. Please keep your confirmation number for rescheduling or cancellation.", 8.5, false, SimplePdf.Ink);

            return ServiceResult<TicketFile>.Ok(new TicketFile { Bytes = pdf.Build(), FileName = $"AeroFlow-Ticket-{d.Trip.BookingRef}.pdf" });
        }
    }
}
