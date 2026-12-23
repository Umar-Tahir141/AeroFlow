using AeroFlow.Options;
using Microsoft.Extensions.Options;

namespace AeroFlow.Services
{
    public record PaymentResult(bool Success, string Reference, string Message);

    /// <summary>Payment abstraction. The only implementation is simulated: no money ever moves.</summary>
    public interface IPaymentService
    {
        Task<PaymentResult> ChargeAsync(string? cardLast4, decimal amount, string description);
        Task<PaymentResult> RefundAsync(string? cardLast4, decimal amount, string description);
    }

    /// <summary>
    /// SIMULATED payment provider. Charges succeed unless the card ends with the configured
    /// failing digits (Payment:FailingCardLast4) or the card is missing. No external gateway is contacted.
    /// </summary>
    public class SimulatedPaymentService : IPaymentService
    {
        private readonly PaymentOptions _o;
        public SimulatedPaymentService(IOptions<PaymentOptions> o) => _o = o.Value;

        public Task<PaymentResult> ChargeAsync(string? cardLast4, decimal amount, string description)
        {
            if (string.IsNullOrEmpty(cardLast4))
                return Task.FromResult(new PaymentResult(false, Ref("SIMPAY"), "SIMULATED payment failed: no preferred card on file."));
            if (cardLast4 == _o.FailingCardLast4)
                return Task.FromResult(new PaymentResult(false, Ref("SIMPAY"), "SIMULATED payment declined (test card). No money was moved."));
            return Task.FromResult(new PaymentResult(true, Ref("SIMPAY"), $"SIMULATED payment of {amount:N2} approved. No real money was transferred."));
        }

        public Task<PaymentResult> RefundAsync(string? cardLast4, decimal amount, string description)
        {
            if (string.IsNullOrEmpty(cardLast4))
                return Task.FromResult(new PaymentResult(false, Ref("SIMREF"), "SIMULATED refund failed: no card on file."));
            if (cardLast4 == _o.FailingCardLast4)
                return Task.FromResult(new PaymentResult(false, Ref("SIMREF"), "SIMULATED refund failed (test card)."));
            return Task.FromResult(new PaymentResult(true, Ref("SIMREF"), $"SIMULATED refund of {amount:N2} recorded. No real money was transferred."));
        }

        private static string Ref(string p) => AeroFlow.Infrastructure.ReferenceNumber.Generate(p, 10);
    }
}
