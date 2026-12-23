using AeroFlow.Options;
using Microsoft.Extensions.Options;

namespace AeroFlow.Services
{
    public record PriceQuote(decimal Total, decimal Multiplier, string TierLabel, IReadOnlyList<decimal> PerLeg);

    public interface IPricingService
    {
        /// <summary>Flexible pricing: base fares x party factor x early/late multiplier.</summary>
        PriceQuote Quote(IReadOnlyList<decimal> legBaseFares, int adults, int children, int seniors, DateTime firstDepartureUtc, DateTime nowUtc);
        decimal PartyFactor(int adults, int children, int seniors);
        /// <summary>Refund percentage for a given number of days before departure.</summary>
        int RefundPercent(double daysBeforeDeparture);
        IReadOnlyList<RefundRule> RefundRules { get; }
    }

    public class PricingService : IPricingService
    {
        private readonly AeroFlowOptions _o;
        public PricingService(IOptions<AeroFlowOptions> o) => _o = o.Value;

        public IReadOnlyList<RefundRule> RefundRules => _o.RefundRules.OrderByDescending(r => r.MinDaysBeforeDeparture).ToList();

        public decimal PartyFactor(int adults, int children, int seniors) =>
            adults + children * _o.ChildFareFactor + seniors * _o.SeniorFareFactor;

        public PriceQuote Quote(IReadOnlyList<decimal> legBaseFares, int adults, int children, int seniors, DateTime firstDepartureUtc, DateTime nowUtc)
        {
            double days = (firstDepartureUtc - nowUtc).TotalDays;
            var tier = _o.PricingTiers.OrderByDescending(t => t.MinDaysBeforeDeparture)
                           .FirstOrDefault(t => days >= t.MinDaysBeforeDeparture)
                       ?? _o.PricingTiers.OrderBy(t => t.MinDaysBeforeDeparture).First();
            decimal party = PartyFactor(adults, children, seniors);
            var perLeg = legBaseFares.Select(f => Math.Round(f * party * tier.Multiplier, 2)).ToList();
            return new PriceQuote(perLeg.Sum(), tier.Multiplier, tier.Label, perLeg);
        }

        public int RefundPercent(double daysBeforeDeparture)
        {
            var rule = RefundRules.FirstOrDefault(r => daysBeforeDeparture >= r.MinDaysBeforeDeparture);
            return rule?.RefundPercent ?? 0;
        }
    }
}
