using KirubaGST.Domain;

namespace KirubaGST.Tests;

public class GstRulesTests
{
    [Fact]
    public void Intra_state_splits_rate_into_cgst_and_sgst()
    {
        var t = GstRules.Calculate(10_000m, 18m, SupplyType.Intra);

        Assert.Equal(900m, t.Cgst);
        Assert.Equal(900m, t.Sgst);
        Assert.Equal(0m, t.Igst);
        Assert.Equal(11_800m, t.Total);
    }

    [Fact]
    public void Intra_state_27500_at_18_percent_totals_32450()
    {
        var t = GstRules.Calculate(27_500m, 18m, SupplyType.Intra);

        Assert.Equal(2_475m, t.Cgst);
        Assert.Equal(2_475m, t.Sgst);
        Assert.Equal(32_450m, t.Total);
    }

    [Fact]
    public void Inter_state_uses_full_rate_as_igst()
    {
        var t = GstRules.Calculate(10_000m, 18m, SupplyType.Inter);

        Assert.Equal(0m, t.Cgst);
        Assert.Equal(0m, t.Sgst);
        Assert.Equal(1_800m, t.Igst);
        Assert.Equal(11_800m, t.Total);
    }

    [Fact]
    public void Money_is_rounded_half_away_from_zero_to_two_decimals()
    {
        var t = GstRules.Calculate(1.005m, 0m, SupplyType.Inter);
        Assert.Equal(1.01m, t.Taxable);
    }

    [Theory]
    [InlineData("2026-11-15", "2026-27")]
    [InlineData("2027-02-10", "2026-27")]
    [InlineData("2027-04-01", "2027-28")]
    [InlineData("2099-12-31", "2099-00")]
    public void Financial_year_runs_april_to_march(string date, string expected) =>
        Assert.Equal(expected, GstRules.FinancialYearFor(DateOnly.Parse(date)));

    [Theory]
    [InlineData("27AAPFU0939F1ZV", true)]
    [InlineData("27aapfu0939f1zv", false)]
    [InlineData("27AAPFU0939F0ZV", false)]
    [InlineData("123", false)]
    public void Gstin_format_is_checked(string gstin, bool expected) =>
        Assert.Equal(expected, GstRules.IsValidGstin(gstin));

    [Fact]
    public void Sales_invoices_have_no_party_key()
    {
        Assert.Equal("", GstRules.PartyKeyFor(InvoiceType.Sales, "Anyone", "27AAPFU0939F1ZV"));
    }

    [Fact]
    public void Purchase_party_key_prefers_gstin_and_normalizes()
    {
        Assert.Equal("27AAPFU0939F1ZV",
            GstRules.PartyKeyFor(InvoiceType.Purchase, "Some  Party", " 27aapfu0939f1zv "));
        Assert.Equal("SOME PARTY",
            GstRules.PartyKeyFor(InvoiceType.Purchase, "  some   party ", null));
    }

    [Fact]
    public void Validation_rejects_bad_rate_date_and_negative_value()
    {
        var input = new InvoiceInput(InvoiceType.Sales, "Party", null, "INV-1",
            new DateOnly(2026, 5, 10), SupplyType.Intra, 7m, -1m);

        var errors = GstRules.ValidateInvoice(input, 2026, 6);

        Assert.Contains(errors, e => e.Contains("GST rate"));
        Assert.Contains(errors, e => e.Contains("Taxable value cannot be negative"));
        Assert.Contains(errors, e => e.Contains("books month"));
    }

    [Fact]
    public void Validation_accepts_a_correct_invoice()
    {
        var input = new InvoiceInput(InvoiceType.Purchase, "Party", "27AAPFU0939F1ZV", "INV-1",
            new DateOnly(2026, 6, 10), SupplyType.Intra, 18m, 10_000m);

        Assert.Empty(GstRules.ValidateInvoice(input, 2026, 6));
    }
}
