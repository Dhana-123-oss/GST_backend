using KirubaGST.Domain;
using KirubaGST.Infrastructure;
using Microsoft.EntityFrameworkCore;

namespace KirubaGST.Api;

/// <summary>Builds books-month summaries with one aggregate query.</summary>
public static class BookMapper
{
    public static async Task<List<BooksMonthDto>> ToDtosAsync(AppDbContext db, IQueryable<BooksMonth> books)
    {
        var list = await books.OrderBy(b => b.Year).ThenBy(b => b.Month).ToListAsync();
        var ids = list.Select(b => b.Id).ToList();

        var agg = await db.Invoices
            .Where(i => ids.Contains(i.BooksMonthId))
            .GroupBy(i => new { i.BooksMonthId, i.InvoiceType, i.Status })
            .Select(g => new
            {
                g.Key.BooksMonthId,
                g.Key.InvoiceType,
                g.Key.Status,
                Taxable = g.Sum(x => x.TaxableValue),
                Gst = g.Sum(x => x.Cgst + x.Sgst + x.Igst),
                Count = g.Count()
            })
            .ToListAsync();

        return list.Select(b =>
        {
            var rows = agg.Where(a => a.BooksMonthId == b.Id).ToList();
            return new BooksMonthDto(
                b.Id, b.GstRegistrationId, b.Year, b.Month, b.FinancialYear, b.Status, b.ReopenReason,
                DraftCount: rows.Where(r => r.Status == InvoiceStatus.Draft).Sum(r => r.Count),
                VerifiedCount: rows.Where(r => r.Status == InvoiceStatus.Verified).Sum(r => r.Count),
                PurchaseTaxable: rows.Where(r => r.InvoiceType == InvoiceType.Purchase).Sum(r => r.Taxable),
                PurchaseGst: rows.Where(r => r.InvoiceType == InvoiceType.Purchase).Sum(r => r.Gst),
                SalesTaxable: rows.Where(r => r.InvoiceType == InvoiceType.Sales).Sum(r => r.Taxable),
                SalesGst: rows.Where(r => r.InvoiceType == InvoiceType.Sales).Sum(r => r.Gst));
        }).ToList();
    }

    public static InvoiceDto ToDto(Invoice i) => new(
        i.Id, i.BooksMonthId, i.InvoiceType, i.PartyName, i.PartyGstin, i.InvoiceNumber, i.InvoiceDate,
        i.FinancialYear, i.SupplyType, i.GstRate, i.TaxableValue, i.Cgst, i.Sgst, i.Igst, i.Total,
        i.Status, i.Version, i.CreatedBy, i.UpdatedBy, i.VerifiedBy);
}
