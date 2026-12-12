using KirubaGST.Domain;
using KirubaGST.Infrastructure;
using KirubaGST.Infrastructure.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace KirubaGST.Api.Controllers;

[ApiController]
[Authorize(Roles = "Admin,Auditor")]
[Route("api/clients")]
public class ClientsController(AppDbContext db, AuditService audit) : ControllerBase
{
    [HttpGet]
    public async Task<IActionResult> List([FromQuery] string? q)
    {
        var query = db.Clients.AsNoTracking().AsQueryable();
        if (!string.IsNullOrWhiteSpace(q))
        {
            var term = q.Trim().ToLower();
            query = query.Where(c => c.BusinessName.ToLower().Contains(term) || c.ClientCode.ToLower().Contains(term));
        }
        var rows = await query.OrderBy(c => c.ClientCode).ToListAsync();
        return Ok(rows.Select(ToDto));
    }

    [HttpGet("{id:guid}")]
    public async Task<IActionResult> Get(Guid id)
    {
        var c = await db.Clients.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id);
        return c is null ? NotFound() : Ok(ToDto(c));
    }

    [HttpPost]
    public async Task<IActionResult> Create(ClientRequest request)
    {
        var error = Validate(request);
        if (error is not null) return BadRequest(new ApiError(error));
        var code = request.ClientCode.Trim().ToUpperInvariant();
        if (await db.Clients.AnyAsync(c => c.ClientCode == code))
            return Conflict(new ApiError("Client code already exists."));

        var client = new Client
        {
            CreatedBy = User.UserName(),
            UpdatedBy = User.UserName()
        };
        Apply(client, request, code);
        db.Clients.Add(client);
        audit.Add(User, "CreateClient", "Client", client.Id.ToString(), new { client.ClientCode, client.BusinessName });
        await db.SaveChangesAsync();
        return CreatedAtAction(nameof(Get), new { id = client.Id }, ToDto(client));
    }

    [HttpPut("{id:guid}")]
    public async Task<IActionResult> Update(Guid id, ClientRequest request)
    {
        var error = Validate(request);
        if (error is not null) return BadRequest(new ApiError(error));
        var client = await db.Clients.FirstOrDefaultAsync(c => c.Id == id);
        if (client is null) return NotFound();

        var code = request.ClientCode.Trim().ToUpperInvariant();
        if (await db.Clients.AnyAsync(c => c.ClientCode == code && c.Id != id))
            return Conflict(new ApiError("Client code already exists."));

        Apply(client, request, code);
        client.UpdatedBy = User.UserName();
        client.UpdatedAtUtc = DateTime.UtcNow;
        audit.Add(User, "UpdateClient", "Client", id.ToString(), new { client.ClientCode, client.BusinessName, client.Status });
        await db.SaveChangesAsync();
        return Ok(ToDto(client));
    }

    private static string? Validate(ClientRequest r)
    {
        if (string.IsNullOrWhiteSpace(r.ClientCode)) return "Client code is required.";
        if (string.IsNullOrWhiteSpace(r.BusinessName)) return "Business name is required.";
        if (r.Pan is not null && r.Pan.Trim().Length > 0 && !System.Text.RegularExpressions.Regex.IsMatch(r.Pan.Trim().ToUpperInvariant(), "^[A-Z]{5}[0-9]{4}[A-Z]$"))
            return "PAN format is invalid.";
        return null;
    }

    private static void Apply(Client c, ClientRequest r, string code)
    {
        c.ClientCode = code;
        c.BusinessName = r.BusinessName.Trim();
        c.ProprietorName = Clean(r.ProprietorName);
        c.BusinessCategory = Clean(r.BusinessCategory);
        c.Pan = Clean(r.Pan)?.ToUpperInvariant();
        c.Mobile = Clean(r.Mobile);
        c.Email = Clean(r.Email);
        c.Address = Clean(r.Address);
        c.State = string.IsNullOrWhiteSpace(r.State) ? "Tamil Nadu" : r.State.Trim();
        c.Status = r.Status;
        c.RegistrationDate = r.RegistrationDate;
    }

    private static string? Clean(string? s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();

    private static ClientDto ToDto(Client c) => new(
        c.Id, c.ClientCode, c.BusinessName, c.ProprietorName, c.BusinessCategory, c.Pan,
        c.Mobile, c.Email, c.Address, c.State, c.Status, c.RegistrationDate);
}
