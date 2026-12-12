using KirubaGST.Domain;
using KirubaGST.Infrastructure;
using KirubaGST.Infrastructure.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace KirubaGST.Api.Controllers;

[ApiController]
[Authorize]
[Route("api/registrations")]
public class RegistrationsController(AppDbContext db, AccessService access, AuditService audit) : ControllerBase
{
    [HttpGet]
    public async Task<IActionResult> List(
        [FromQuery] Guid? clientId,
        [FromQuery] string? q,
        [FromQuery] RegistrationType? registrationType,
        [FromQuery] FilingFrequency? filingFrequency,
        [FromQuery] bool? isActive)
    {
        var ids = access.AccessibleRegistrationIds(User);
        var query = db.GstRegistrations.AsNoTracking()
            .Where(r => ids.Contains(r.Id))
            .Join(db.Clients, r => r.ClientId, c => c.Id, (r, c) => new { r, c });

        if (clientId is not null) query = query.Where(x => x.r.ClientId == clientId);
        if (registrationType is not null) query = query.Where(x => x.r.RegistrationType == registrationType);
        if (filingFrequency is not null) query = query.Where(x => x.r.FilingFrequency == filingFrequency);
        if (isActive is not null) query = query.Where(x => x.r.IsActive == isActive);
        if (!string.IsNullOrWhiteSpace(q))
        {
            var term = q.Trim().ToLower();
            query = query.Where(x => x.r.Gstin.ToLower().Contains(term) || x.r.LegalName.ToLower().Contains(term)
                || x.c.BusinessName.ToLower().Contains(term) || x.c.ClientCode.ToLower().Contains(term));
        }

        // Newest registrations first.
        var rows = await query
            .OrderByDescending(x => x.r.CreatedAtUtc).ThenBy(x => x.r.Gstin)
            .ToListAsync();
        return Ok(rows.Select(x => ToDto(x.r, x.c)));
    }

    [HttpGet("{id:guid}")]
    public async Task<IActionResult> Get(Guid id)
    {
        if (!await access.CanAccessAsync(User, id)) return NotFound();
        var row = await db.GstRegistrations.AsNoTracking()
            .Join(db.Clients, r => r.ClientId, c => c.Id, (r, c) => new { r, c })
            .FirstOrDefaultAsync(x => x.r.Id == id);
        return row is null ? NotFound() : Ok(ToDto(row.r, row.c));
    }

    [HttpGet("{id:guid}/books")]
    public async Task<IActionResult> Books(Guid id)
    {
        if (!await access.CanAccessAsync(User, id)) return NotFound();
        return Ok(await BookMapper.ToDtosAsync(db, db.BooksMonths.AsNoTracking().Where(b => b.GstRegistrationId == id)));
    }

    /// <summary>Supplier suggestions for purchase entry, from earlier purchase invoices.</summary>
    [HttpGet("{id:guid}/parties")]
    public async Task<IActionResult> Parties(Guid id, [FromQuery] string? q)
    {
        if (!await access.CanAccessAsync(User, id)) return NotFound();
        var query = db.Invoices.AsNoTracking()
            .Where(i => i.GstRegistrationId == id && i.InvoiceType == InvoiceType.Purchase);
        if (!string.IsNullOrWhiteSpace(q))
        {
            var term = q.Trim().ToUpper();
            query = query.Where(i => i.PartyName.ToUpper().Contains(term) || (i.PartyGstin != null && i.PartyGstin.Contains(term)));
        }
        var parties = await query
            .GroupBy(i => new { i.PartyName, i.PartyGstin })
            .Select(g => new { g.Key.PartyName, g.Key.PartyGstin, Count = g.Count() })
            .OrderByDescending(p => p.Count).ThenBy(p => p.PartyName)
            .Take(20)
            .ToListAsync();
        return Ok(parties);
    }

    [Authorize(Roles = "Admin,Auditor")]
    [HttpPost]
    public async Task<IActionResult> Create(RegistrationRequest request)
    {
        var gstin = request.Gstin?.Trim().ToUpperInvariant() ?? "";
        var error = Validate(request, gstin);
        if (error is not null) return BadRequest(new ApiError(error));

        var client = await db.Clients.FirstOrDefaultAsync(c => c.Id == request.ClientId);
        if (client is null) return BadRequest(new ApiError("Client does not exist."));
        if (await db.GstRegistrations.AnyAsync(r => r.Gstin == gstin))
            return Conflict(new ApiError("This GSTIN is already registered."));

        var reg = new GstRegistration
        {
            ClientId = client.Id,
            CreatedBy = User.UserName(),
            UpdatedBy = User.UserName()
        };
        Apply(reg, request, gstin);
        db.GstRegistrations.Add(reg);
        audit.Add(User, "CreateRegistration", "GstRegistration", reg.Id.ToString(), new { gstin });
        await db.SaveChangesAsync();
        return CreatedAtAction(nameof(Get), new { id = reg.Id }, ToDto(reg, client));
    }

    [Authorize(Roles = "Admin,Auditor")]
    [HttpPut("{id:guid}")]
    public async Task<IActionResult> Update(Guid id, RegistrationRequest request)
    {
        var gstin = request.Gstin?.Trim().ToUpperInvariant() ?? "";
        var error = Validate(request, gstin);
        if (error is not null) return BadRequest(new ApiError(error));

        var reg = await db.GstRegistrations.FirstOrDefaultAsync(r => r.Id == id);
        if (reg is null) return NotFound();
        var client = await db.Clients.FirstOrDefaultAsync(c => c.Id == request.ClientId);
        if (client is null) return BadRequest(new ApiError("Client does not exist."));
        if (await db.GstRegistrations.AnyAsync(r => r.Gstin == gstin && r.Id != id))
            return Conflict(new ApiError("This GSTIN is already registered."));

        Apply(reg, request, gstin);
        reg.UpdatedBy = User.UserName();
        reg.UpdatedAtUtc = DateTime.UtcNow;
        audit.Add(User, "UpdateRegistration", "GstRegistration", id.ToString(), new { gstin, request.IsActive });
        await db.SaveChangesAsync();
        return Ok(ToDto(reg, client));
    }

    private static string? Validate(RegistrationRequest r, string gstin)
    {
        if (!GstRules.IsValidGstin(gstin)) return "GSTIN is invalid.";
        if (string.IsNullOrWhiteSpace(r.LegalName)) return "Legal name is required.";
        return null;
    }

    private static void Apply(GstRegistration reg, RegistrationRequest r, string gstin)
    {
        reg.Gstin = gstin;
        reg.StateCode = gstin[..2];
        reg.LegalName = r.LegalName.Trim();
        reg.RegistrationType = r.RegistrationType;
        reg.FilingFrequency = r.FilingFrequency;
        reg.IsActive = r.IsActive;
        reg.ClientId = r.ClientId;
    }

    private static RegistrationDto ToDto(GstRegistration r, Client c) => new(
        r.Id, r.ClientId, c.BusinessName, c.ClientCode, r.Gstin, r.LegalName, r.StateCode,
        r.RegistrationType, r.FilingFrequency, r.IsActive);
}
