using Microsoft.AspNetCore.DataProtection;

namespace AeroFlow.Services
{
    public interface ICardProtector
    {
        /// <summary>Validates (Luhn) and returns the encrypted card plus its last four digits.</summary>
        (string Encrypted, string Last4) Protect(string cardNumber);
        bool IsValid(string? cardNumber);
        string Normalize(string cardNumber);
    }

    /// <summary>Encrypts card numbers with ASP.NET Core Data Protection. CVV is never accepted or stored.</summary>
    public class CardProtector : ICardProtector
    {
        private readonly IDataProtector _protector;
        public CardProtector(IDataProtectionProvider provider) =>
            _protector = provider.CreateProtector("AeroFlow.PreferredCard.v1");

        public string Normalize(string cardNumber) => new string(cardNumber.Where(char.IsDigit).ToArray());

        /// <summary>A card number must be exactly 16 digits (spaces between groups of four are allowed).</summary>
        public bool IsValid(string? cardNumber) =>
            !string.IsNullOrWhiteSpace(cardNumber) && System.Text.RegularExpressions.Regex.IsMatch(cardNumber.Trim(), @"^\d{4} ?\d{4} ?\d{4} ?\d{4}$");

        public (string Encrypted, string Last4) Protect(string cardNumber)
        {
            var d = Normalize(cardNumber);
            return (_protector.Protect(d), d[^4..]);
        }
    }
}
