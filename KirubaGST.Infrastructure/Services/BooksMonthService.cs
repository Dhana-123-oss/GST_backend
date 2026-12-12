using KirubaGST.Domain;
using Microsoft.EntityFrameworkCore;

namespace KirubaGST.Infrastructure.Services;

public class BooksMonthService(AppDbContext db)
{
    /// <summary>Returns the books month, creating it (not yet saved) when missing.</summary>
    public async Task<BooksMonth> GetOrCreateAsync(Guid registrationId, int year, int month, string userName)
    {
        var existing = await db.BooksMonths.FirstOrDefaultAsync(m =>
            m.GstRegistrationId == registrationId && m.Year == year && m.Month == month);
        if (existing is not null) return existing;

        var fy = GstRules.FinancialYearFor(new DateOnly(year, month, 1));
        var created = new BooksMonth
        {
            GstRegistrationId = registrationId,
            Year = year,
            Month = month,
            FinancialYear = fy,
            Status = BooksMonthStatus.Open,
            CreatedBy = userName,
            UpdatedBy = userName
        };
        db.BooksMonths.Add(created);
        return created;
    }
}
