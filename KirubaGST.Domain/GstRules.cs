using System.Text.RegularExpressions;

namespace KirubaGST.Domain;

public readonly record struct TaxBreakup(decimal Taxable, decimal Cgst, decimal Sgst, decimal Igst)
{
    public decimal Total => Taxable + Cgst + Sgst + Igst;
}

public record InvoiceInput(
    InvoiceType Type,
    string PartyName,
    string? PartyGstin,
    string InvoiceNumber,
    DateOnly InvoiceDate,
    SupplyType SupplyType,
    decimal GstRate,
    decimal TaxableValue);

/// <summary>Pure GST business rules. No database or framework dependencies.</summary>
public static class GstRules
{
    public static readonly decimal[] AllowedRates = [0m, 0.1m, 0.25m, 1.5m, 3m, 5m, 12m, 18m, 28m];

    private static readonly Regex GstinPattern =
        new(@"^\d{2}[A-Z]{5}\d{4}[A-Z][1-9A-Z]Z[0-9A-Z]$", RegexOptions.Compiled);

    public static decimal Round2(decimal value) => Math.Round(value, 2, MidpointRounding.AwayFromZero);

    /// <summary>Intra-state: CGST + SGST each half the rate. Inter-state: IGST at full rate.</summary>
    public static TaxBreakup Calculate(decimal taxable, decimal ratePercent, SupplyType supply)
    {
        var t = Round2(taxable);
        if (supply == SupplyType.Intra)
        {
            var half = Round2(t * ratePercent / 200m);
            return new TaxBreakup(t, half, half, 0m);
        }
        return new TaxBreakup(t, 0m, 0m, Round2(t * ratePercent / 100m));
    }

    /// <summary>Indian financial year (April to March), e.g. 2026-11-15 -> "2026-27".</summary>
    public static string FinancialYearFor(DateOnly date) =>
        date.Month >= 4
            ? $"{date.Year}-{(date.Year + 1) % 100:00}"
            : $"{date.Year - 1}-{date.Year % 100:00}";

    /// <summary>Trims and collapses spaces, uppercases. Leading zeros are preserved.</summary>
    public static string NormalizeText(string? value) =>
        string.Join(' ', (value ?? "").Split(' ', StringSplitOptions.RemoveEmptyEntries)).ToUpperInvariant();

    public static bool IsValidGstin(string? gstin) => gstin is not null && GstinPattern.IsMatch(gstin);

    public static string PartyKeyFor(InvoiceType type, string partyName, string? partyGstin)
    {
        if (type == InvoiceType.Sales) return "";
        return NormalizeText(string.IsNullOrWhiteSpace(partyGstin) ? partyName : partyGstin);
    }

    public static IReadOnlyList<string> ValidateInvoice(InvoiceInput input, int booksYear, int booksMonth)
    {
        var errors = new List<string>();

        if (string.IsNullOrWhiteSpace(input.InvoiceNumber))
            errors.Add("Invoice number is required.");
        else if (input.InvoiceNumber.Trim().Length > 50)
            errors.Add("Invoice number must be 50 characters or fewer.");

        if (string.IsNullOrWhiteSpace(input.PartyName))
            errors.Add("Party name is required.");
        else if (input.PartyName.Trim().Length > 200)
            errors.Add("Party name must be 200 characters or fewer.");

        if (input.InvoiceDate == default)
            errors.Add("Invoice date is required.");
        else if (input.InvoiceDate.Year != booksYear || input.InvoiceDate.Month != booksMonth)
            errors.Add($"Invoice date must fall in the selected books month ({booksMonth:00}/{booksYear}).");

        if (!string.IsNullOrWhiteSpace(input.PartyGstin) && !IsValidGstin(input.PartyGstin.Trim().ToUpperInvariant()))
            errors.Add("Party GSTIN is invalid.");

        if (!AllowedRates.Contains(input.GstRate))
            errors.Add("GST rate is not a valid slab.");

        if (input.TaxableValue < 0)
            errors.Add("Taxable value cannot be negative.");
        else if (input.TaxableValue > 999_999_999_999.99m)
            errors.Add("Taxable value is too large.");

        return errors;
    }
}
