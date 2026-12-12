using KirubaGST.Domain;
using KirubaGST.Infrastructure;
using KirubaGST.Infrastructure.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace KirubaGST.Api.Controllers;

[ApiController]
[Authorize(Roles = "Admin,Staff")]
[Route("api/invoices")]
public class InvoicesController(AppDbContext db, AccessService access, AuditService audit) : ControllerBase
{
    [HttpDelete("{id:guid}")]
    public async Task<IActionResult> Delete(Guid id, [FromQuery] int? version)
    {
        var invoice = await db.Invoices.FirstOrDefaultAsync(i => i.Id == id);
        if (invoice is null || !await access.CanAccessAsync(User, invoice.GstRegistrationId)) return NotFound();

        var book = await db.BooksMonths.FirstAsync(b => b.Id == invoice.BooksMonthId);
        if (book.Status == BooksMonthStatus.Locked)
            return Conflict(new ApiError("This books month is locked. An Auditor must reopen it before changes."));
        if (invoice.Status != InvoiceStatus.Draft)
            return Conflict(new ApiError("Only draft invoices can be deleted."));
        if (version is not null && version != invoice.Version)
            return Conflict(new ApiError("This invoice was changed by someone else. Reload and try again."));

        if (book.Status == BooksMonthStatus.InReview) book.Status = BooksMonthStatus.Open;
        book.UpdatedBy = User.UserName();
        book.UpdatedAtUtc = DateTime.UtcNow;

        db.Invoices.Remove(invoice);
        audit.Add(User, "DeleteInvoice", "Invoice", id.ToString(),
            new { invoice.InvoiceNumber, invoice.PartyName, invoice.InvoiceDate });
        await db.SaveChangesAsync();
        return NoContent();
    }
}
