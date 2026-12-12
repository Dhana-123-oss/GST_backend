using KirubaGST.Infrastructure;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace KirubaGST.Api.Controllers;

[ApiController]
[Authorize(Roles = "Admin,Auditor")]
[Route("api/audit")]
public class AuditController(AppDbContext db) : ControllerBase
{
    [HttpGet]
    public async Task<ActionResult<IReadOnlyList<AuditDto>>> List([FromQuery] int take = 200, [FromQuery] string? q = null)
    {
        take = Math.Clamp(take, 1, 500);
        var query = db.AuditLogs.AsNoTracking().AsQueryable();
        if (!string.IsNullOrWhiteSpace(q))
        {
            var term = q.Trim();
            query = query.Where(a => a.UserName.Contains(term) || a.Action.Contains(term) || a.EntityType.Contains(term));
        }

        var rows = await query
            .OrderByDescending(a => a.Id)
            .Take(take)
            .Select(a => new AuditDto(a.Id, a.TimestampUtc, a.UserName, a.Action, a.EntityType, a.EntityId, a.Details))
            .ToListAsync();
        return Ok(rows);
    }
}
