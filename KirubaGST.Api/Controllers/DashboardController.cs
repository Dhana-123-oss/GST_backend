using KirubaGST.Domain;
using KirubaGST.Infrastructure;
using KirubaGST.Infrastructure.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace KirubaGST.Api.Controllers;

[ApiController]
[Authorize]
[Route("api/dashboard")]
public class DashboardController(AppDbContext db, AccessService access) : ControllerBase
{
    [HttpGet]
    public async Task<ActionResult<DashboardDto>> Get()
    {
        var ids = access.AccessibleRegistrationIds(User);

        var registrations = await db.GstRegistrations.CountAsync(r => ids.Contains(r.Id));

        var books = db.BooksMonths.AsNoTracking().Where(b => ids.Contains(b.GstRegistrationId));
        var statusCounts = await books
            .GroupBy(b => b.Status)
            .Select(g => new { Status = g.Key, Count = g.Count() })
            .ToListAsync();

        var invoices = db.Invoices.AsNoTracking().Where(i => ids.Contains(i.GstRegistrationId));
        var draft = await invoices.CountAsync(i => i.Status == InvoiceStatus.Draft);
        var verified = await invoices.CountAsync(i => i.Status == InvoiceStatus.Verified);

        var recent = (await books
                .Join(db.GstRegistrations, b => b.GstRegistrationId, r => r.Id, (b, r) => new { b, r })
                .OrderByDescending(x => x.b.Year).ThenByDescending(x => x.b.Month).ThenBy(x => x.r.LegalName)
                .Take(10)
                .Select(x => new DashboardBooksRow(
                    x.b.Id, x.r.Id, x.r.LegalName, x.r.Gstin, x.b.Year, x.b.Month, x.b.Status,
                    db.Invoices.Count(i => i.BooksMonthId == x.b.Id && i.Status == InvoiceStatus.Draft)))
                .ToListAsync())
            .ToList();

        int CountOf(BooksMonthStatus status) =>
            statusCounts.FirstOrDefault(s => s.Status == status)?.Count ?? 0;

        return Ok(new DashboardDto(
            registrations,
            CountOf(BooksMonthStatus.Open),
            CountOf(BooksMonthStatus.InReview),
            CountOf(BooksMonthStatus.Locked),
            draft,
            verified,
            recent));
    }
}
