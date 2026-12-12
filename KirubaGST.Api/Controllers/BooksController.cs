using System.Globalization;
using ClosedXML.Excel;
using KirubaGST.Domain;
using KirubaGST.Infrastructure;
using KirubaGST.Infrastructure.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace KirubaGST.Api.Controllers;

public record BookDetailDto(BooksMonthDto Book, IReadOnlyList<InvoiceDto> Invoices);

[ApiController]
[Authorize]
[Route("api/books")]
public class BooksController(
    AppDbContext db,
    AccessService access,
    BooksMonthService books,
    AuditService audit) : ControllerBase
{
    private const int MaxBatch = 500;
    private const long MaxImportBytes = 5 * 1024 * 1024;
    private static readonly string[] DateFormats = ["dd-MM-yyyy", "dd/MM/yyyy", "d-M-yyyy", "d/M/yyyy", "yyyy-MM-dd"];
    private static readonly (string Key, string Label)[] ImportColumns =
    [
        ("invoicedate", "Invoice Date"), ("invoiceno", "Invoice No"), ("partyname", "Party Name"),
        ("supplytype", "Supply Type"), ("gstrate", "GST Rate %"), ("taxablevalue", "Taxable Value")
    ];

    [Authorize(Roles = "Admin,Staff")]
    [HttpPost("open")]
    public async Task<IActionResult> Open(OpenBooksRequest request)
    {
        if (request.Month < 1 || request.Month > 12 || request.Year < 2000 || request.Year > 2100)
            return BadRequest(new ApiError("Year or month is invalid."));
        if (!await access.CanAccessAsync(User, request.RegistrationId)) return NotFound();

        var book = await books.GetOrCreateAsync(request.RegistrationId, request.Year, request.Month, User.UserName());
        if (db.Entry(book).State == EntityState.Added)
            audit.Add(User, "OpenBooksMonth", "BooksMonth", book.Id.ToString(), new { request.Year, request.Month });

        try
        {
            await db.SaveChangesAsync();
        }
        catch (DbUpdateException)
        {
            return Conflict(new ApiError("This books month was just opened by someone else. Please try again."));
        }
        return Ok(await SummaryAsync(book.Id));
    }

    [HttpGet("{id:guid}")]
    public async Task<IActionResult> Get(Guid id)
    {
        var detail = await DetailAsync(id);
        return detail is null ? NotFound() : Ok(detail);
    }

    [Authorize(Roles = "Admin,Staff")]
    [HttpPost("{id:guid}/invoices")]
    public async Task<IActionResult> SaveInvoices(Guid id, SaveInvoicesRequest request)
    {
        var book = await LoadAccessibleAsync(id);
        if (book is null) return NotFound();
        if (book.Status == BooksMonthStatus.Locked)
            return Conflict(new ApiError("This books month is locked. An Auditor must reopen it before changes."));
        if (request.Rows.Count > MaxBatch)
            return BadRequest(new ApiError($"A single save can contain at most {MaxBatch} rows."));

        var rowIds = request.Rows.Where(r => r.Id is not null).Select(r => r.Id!.Value).Distinct().ToList();
        var existing = await db.Invoices
            .Where(i => i.BooksMonthId == id && rowIds.Contains(i.Id))
            .ToDictionaryAsync(i => i.Id);

        var rowErrors = new List<RowError>();
        var prepared = new List<Prepared>();
        for (var index = 0; index < request.Rows.Count; index++)
        {
            var row = request.Rows[index];
            var errors = new List<string>();

            Invoice? current = null;
            if (row.Id is not null)
            {
                if (!existing.TryGetValue(row.Id.Value, out current))
                    errors.Add("This invoice no longer exists in this books month.");
            }

            var partyName = (row.PartyName ?? "").Trim();
            var invoiceNumber = (row.InvoiceNumber ?? "").Trim();
            var partyGstin = string.IsNullOrWhiteSpace(row.PartyGstin) ? null : row.PartyGstin.Trim().ToUpperInvariant();

            errors.AddRange(GstRules.ValidateInvoice(
                new InvoiceInput(row.InvoiceType, partyName, partyGstin, invoiceNumber, row.InvoiceDate,
                    row.SupplyType, row.GstRate, row.TaxableValue),
                book.Year, book.Month));

            if (errors.Count > 0)
            {
                rowErrors.Add(new RowError(index, errors));
                continue;
            }

            var tax = GstRules.Calculate(row.TaxableValue, row.GstRate, row.SupplyType);
            prepared.Add(new Prepared(
                index, row, current, row.InvoiceType, row.SupplyType, row.GstRate,
                partyName, partyGstin, invoiceNumber,
                GstRules.PartyKeyFor(row.InvoiceType, partyName, partyGstin),
                GstRules.NormalizeText(invoiceNumber),
                tax));
        }

        // Duplicate check: same registration, financial year, type, party key and normalized invoice number.
        var invoiceNumbers = prepared.Select(p => p.NormalizedInvoiceNumber).Distinct().ToList();
        var stored = await db.Invoices.AsNoTracking()
            .Where(i => i.GstRegistrationId == book.GstRegistrationId
                        && i.FinancialYear == book.FinancialYear
                        && invoiceNumbers.Contains(i.NormalizedInvoiceNumber))
            .Select(i => new { i.Id, i.InvoiceType, i.PartyKey, i.NormalizedInvoiceNumber })
            .ToListAsync();

        var seen = new Dictionary<string, int>();
        foreach (var p in prepared)
        {
            var key = $"{p.InvoiceType}|{p.PartyKey}|{p.NormalizedInvoiceNumber}";
            var clash = stored.Any(s => s.Id != p.Current?.Id && s.InvoiceType == p.InvoiceType
                                        && s.PartyKey == p.PartyKey && s.NormalizedInvoiceNumber == p.NormalizedInvoiceNumber);
            if (clash)
            {
                AddRowError(rowErrors, p.Index, "Duplicate: this invoice number already exists for this party in the financial year.");
            }
            else if (seen.TryGetValue(key, out var firstIndex))
            {
                AddRowError(rowErrors, p.Index, $"Duplicate of row {firstIndex + 1} in this save.");
            }
            else
            {
                seen[key] = p.Index;
            }
        }

        if (rowErrors.Count > 0)
            return BadRequest(new ApiError("Please correct the highlighted rows. Nothing was saved.", rowErrors));

        if (prepared.Any(p => p.Current is not null && p.Current.Version != p.Row.Version))
            return Conflict(new ApiError("Some invoices were changed by someone else. Reload the books and try again."));

        var user = User.UserName();
        var now = DateTime.UtcNow;
        var created = 0;
        var updated = 0;
        var unchanged = 0;
        var changed = new List<Invoice>();

        foreach (var p in prepared)
        {
            if (p.Current is null)
            {
                var inv = new Invoice
                {
                    GstRegistrationId = book.GstRegistrationId,
                    BooksMonthId = book.Id,
                    CreatedBy = user,
                    UpdatedBy = user,
                    Version = 1
                };
                Apply(inv, p);
                db.Invoices.Add(inv);
                changed.Add(inv);
                created++;
            }
            else if (IsSame(p.Current, p))
            {
                unchanged++;
            }
            else
            {
                Apply(p.Current, p);
                // Editing a verified invoice sends it back to draft for re-verification.
                p.Current.Status = InvoiceStatus.Draft;
                p.Current.VerifiedBy = null;
                p.Current.VerifiedAtUtc = null;
                p.Current.Version++;
                p.Current.UpdatedBy = user;
                p.Current.UpdatedAtUtc = now;
                changed.Add(p.Current);
                updated++;
            }
        }

        if (changed.Count > 0)
        {
            // Any edit after submission means the books need review again.
            if (book.Status == BooksMonthStatus.InReview) book.Status = BooksMonthStatus.Open;
            book.UpdatedBy = user;
            book.UpdatedAtUtc = now;
            audit.Add(User, "SaveInvoices", "BooksMonth", book.Id.ToString(), new { created, updated, unchanged });
        }

        try
        {
            await db.SaveChangesAsync();
        }
        catch (DbUpdateException)
        {
            return Conflict(new ApiError("Could not save: a duplicate invoice or a concurrent change was detected. Reload and try again."));
        }

        return Ok(new SaveInvoicesResult(created, updated, unchanged, changed.Select(BookMapper.ToDto).ToList()));
    }

    [Authorize(Roles = "Admin,Staff")]
    [HttpPost("{id:guid}/submit-review")]
    public async Task<IActionResult> SubmitReview(Guid id)
    {
        var book = await LoadAccessibleAsync(id);
        if (book is null) return NotFound();
        if (book.Status == BooksMonthStatus.Locked)
            return Conflict(new ApiError("This books month is locked."));

        if (book.Status == BooksMonthStatus.Open)
        {
            book.Status = BooksMonthStatus.InReview;
            book.UpdatedBy = User.UserName();
            book.UpdatedAtUtc = DateTime.UtcNow;
            audit.Add(User, "SubmitForReview", "BooksMonth", id.ToString());
            await db.SaveChangesAsync();
        }
        return Ok(await SummaryAsync(id));
    }

    [Authorize(Roles = "Auditor")]
    [HttpPost("{id:guid}/verify")]
    public async Task<IActionResult> Verify(Guid id, IdsRequest request)
    {
        var book = await LoadAccessibleAsync(id);
        if (book is null) return NotFound();
        if (book.Status == BooksMonthStatus.Locked)
            return Conflict(new ApiError("This books month is locked."));

        var wanted = request.Ids.Distinct().ToList();
        if (wanted.Count == 0) return BadRequest(new ApiError("Select at least one invoice to verify."));

        var invoices = await db.Invoices
            .Where(i => i.BooksMonthId == id && wanted.Contains(i.Id))
            .ToListAsync();
        if (invoices.Count != wanted.Count)
            return BadRequest(new ApiError("Some invoices do not belong to this books month."));

        var drafts = invoices.Where(i => i.Status == InvoiceStatus.Draft).ToList();
        var user = User.UserName();

        // Maker-checker: the verifier must not be the creator or the last editor.
        var conflicts = drafts.Count(i => i.CreatedBy == user || i.UpdatedBy == user);
        if (conflicts > 0)
            return BadRequest(new ApiError(
                $"You cannot verify {conflicts} invoice(s) that you created or last edited. Another Auditor must verify them."));

        var now = DateTime.UtcNow;
        foreach (var inv in drafts)
        {
            inv.Status = InvoiceStatus.Verified;
            inv.VerifiedBy = user;
            inv.VerifiedAtUtc = now;
            inv.Version++;
        }

        if (drafts.Count > 0)
            audit.Add(User, "VerifyInvoices", "BooksMonth", id.ToString(), new { count = drafts.Count });

        await db.SaveChangesAsync();
        return Ok(await DetailAsync(id));
    }

    [Authorize(Roles = "Auditor")]
    [HttpPost("{id:guid}/lock")]
    public async Task<IActionResult> Lock(Guid id)
    {
        var book = await LoadAccessibleAsync(id);
        if (book is null) return NotFound();
        if (book.Status == BooksMonthStatus.Locked)
            return Conflict(new ApiError("This books month is already locked."));

        var drafts = await db.Invoices.CountAsync(i => i.BooksMonthId == id && i.Status == InvoiceStatus.Draft);
        if (drafts > 0)
            return BadRequest(new ApiError($"{drafts} draft invoice(s) remain. Verify them before locking."));

        var user = User.UserName();
        book.Status = BooksMonthStatus.Locked;
        book.LockedBy = user;
        book.LockedAtUtc = DateTime.UtcNow;
        book.UpdatedBy = user;
        book.UpdatedAtUtc = DateTime.UtcNow;
        audit.Add(User, "LockBooksMonth", "BooksMonth", id.ToString());
        await db.SaveChangesAsync();
        return Ok(await DetailAsync(id));
    }

    [Authorize(Roles = "Auditor")]
    [HttpPost("{id:guid}/reopen")]
    public async Task<IActionResult> Reopen(Guid id, ReopenRequest request)
    {
        var book = await LoadAccessibleAsync(id);
        if (book is null) return NotFound();
        var reason = request.Reason?.Trim() ?? "";
        if (reason.Length == 0) return BadRequest(new ApiError("A reason is required to reopen a locked month."));
        if (reason.Length > 500) return BadRequest(new ApiError("Reason must be 500 characters or fewer."));
        if (book.Status != BooksMonthStatus.Locked)
            return Conflict(new ApiError("Only a locked books month can be reopened."));

        var user = User.UserName();
        book.Status = BooksMonthStatus.Open;
        book.LockedBy = null;
        book.LockedAtUtc = null;
        book.ReopenReason = reason;
        book.UpdatedBy = user;
        book.UpdatedAtUtc = DateTime.UtcNow;
        audit.Add(User, "ReopenBooksMonth", "BooksMonth", id.ToString(), new { reason });
        await db.SaveChangesAsync();
        return Ok(await DetailAsync(id));
    }

    /// <summary>Parses an Export-layout workbook and validates it. Nothing is saved; the client adds the rows to the grid.</summary>
    [Authorize(Roles = "Admin,Staff")]
    [HttpPost("{id:guid}/import")]
    public async Task<IActionResult> Import(Guid id, IFormFile? file)
    {
        var book = await LoadAccessibleAsync(id);
        if (book is null) return NotFound();
        if (book.Status == BooksMonthStatus.Locked)
            return Conflict(new ApiError("This books month is locked. An Auditor must reopen it before changes."));
        if (file is null || file.Length == 0)
            return BadRequest(new ApiError("Choose an Excel (.xlsx) file to import."));
        if (Path.GetExtension(file.FileName).ToLowerInvariant() != ".xlsx")
            return BadRequest(new ApiError("Only .xlsx Excel files can be imported."));
        if (file.Length > MaxImportBytes)
            return BadRequest(new ApiError("The Excel file must be 5 MB or smaller."));

        List<InvoiceRow> rows;
        List<string> problems;
        try
        {
            using var stream = file.OpenReadStream();
            using var workbook = new XLWorkbook(stream);
            (rows, problems) = ReadImportRows(workbook, book);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return BadRequest(new ApiError("The file could not be read. Save it as a normal .xlsx workbook and try again."));
        }

        if (problems.Count > 0)
        {
            var shown = string.Join("; ", problems.Take(20));
            var more = problems.Count > 20 ? $"; and {problems.Count - 20} more" : "";
            return BadRequest(new ApiError($"Import stopped and nothing was added. Fix these in the Excel file: {shown}{more}"));
        }
        if (rows.Count == 0)
            return BadRequest(new ApiError("No invoice rows were found. Use the layout from Export Excel: sheets named Purchase and Sales."));
        if (rows.Count > MaxBatch)
            return BadRequest(new ApiError($"An import can contain at most {MaxBatch} rows."));

        return Ok(new ImportInvoicesResult(rows));
    }

    [Authorize(Roles = "Admin,Auditor")]
    [HttpGet("{id:guid}/export")]
    public async Task<IActionResult> Export(Guid id)
    {
        var book = await LoadAccessibleAsync(id);
        if (book is null) return NotFound();

        var invoices = await db.Invoices.AsNoTracking()
            .Where(i => i.BooksMonthId == id)
            .OrderBy(i => i.InvoiceDate).ThenBy(i => i.InvoiceNumber)
            .ToListAsync();

        using var workbook = new XLWorkbook();
        foreach (var type in new[] { InvoiceType.Purchase, InvoiceType.Sales })
        {
            var sheet = workbook.AddWorksheet(type.ToString());
            string[] headers =
            [
                "Invoice Date", "Invoice No", "Party Name", "Party GSTIN", "Supply Type", "GST Rate %",
                "Taxable Value", "CGST", "SGST", "IGST", "Total", "Status", "Entered By", "Verified By"
            ];
            for (var c = 0; c < headers.Length; c++)
            {
                sheet.Cell(1, c + 1).Value = headers[c];
                sheet.Cell(1, c + 1).Style.Font.Bold = true;
            }

            var row = 2;
            foreach (var inv in invoices.Where(i => i.InvoiceType == type))
            {
                sheet.Cell(row, 1).Value = inv.InvoiceDate.ToDateTime(TimeOnly.MinValue);
                sheet.Cell(row, 1).Style.DateFormat.Format = "dd-mm-yyyy";
                sheet.Cell(row, 2).Value = inv.InvoiceNumber;
                sheet.Cell(row, 3).Value = inv.PartyName;
                sheet.Cell(row, 4).Value = inv.PartyGstin ?? "";
                sheet.Cell(row, 5).Value = inv.SupplyType.ToString();
                sheet.Cell(row, 6).Value = (double)inv.GstRate;
                sheet.Cell(row, 7).Value = (double)inv.TaxableValue;
                sheet.Cell(row, 8).Value = (double)inv.Cgst;
                sheet.Cell(row, 9).Value = (double)inv.Sgst;
                sheet.Cell(row, 10).Value = (double)inv.Igst;
                sheet.Cell(row, 11).Value = (double)inv.Total;
                sheet.Cell(row, 12).Value = inv.Status.ToString();
                sheet.Cell(row, 13).Value = inv.CreatedBy;
                sheet.Cell(row, 14).Value = inv.VerifiedBy ?? "";
                row++;
            }
            sheet.Columns().AdjustToContents();
        }

        using var stream = new MemoryStream();
        workbook.SaveAs(stream);
        var fileName = $"Books-{book.Year}-{book.Month:00}.xlsx";
        return File(stream.ToArray(),
            "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet", fileName);
    }

    /// <summary>Reads the Purchase and Sales sheets (same layout as Export Excel) and validates every row.</summary>
    private static (List<InvoiceRow> Rows, List<string> Problems) ReadImportRows(XLWorkbook workbook, BooksMonth book)
    {
        var rows = new List<InvoiceRow>();
        var problems = new List<string>();
        var sheets = workbook.Worksheets
            .Where(ws => ws.Name.Equals("Purchase", StringComparison.OrdinalIgnoreCase)
                         || ws.Name.Equals("Sales", StringComparison.OrdinalIgnoreCase))
            .ToList();
        if (sheets.Count == 0)
        {
            problems.Add("no sheet named Purchase or Sales was found");
            return (rows, problems);
        }

        foreach (var sheet in sheets)
        {
            var type = sheet.Name.Equals("Sales", StringComparison.OrdinalIgnoreCase) ? InvoiceType.Sales : InvoiceType.Purchase;
            var headers = new Dictionary<string, int>();
            foreach (var cell in sheet.Row(1).CellsUsed())
                headers[new string(cell.GetString().Where(char.IsLetter).ToArray()).ToLowerInvariant()] = cell.Address.ColumnNumber;

            var missing = ImportColumns.Where(c => !headers.ContainsKey(c.Key)).Select(c => c.Label).ToList();
            if (missing.Count > 0)
            {
                problems.Add($"{sheet.Name} sheet is missing column(s): {string.Join(", ", missing)}");
                continue;
            }

            var lastRow = sheet.LastRowUsed()?.RowNumber() ?? 1;
            for (var r = 2; r <= lastRow; r++)
            {
                var row = sheet.Row(r);
                IXLCell? CellOf(string key) => headers.TryGetValue(key, out var c) ? row.Cell(c) : null;
                string Text(string key) => CellOf(key)?.GetString().Trim() ?? "";

                if (ImportColumns.All(c => Text(c.Key) == "")) continue; // blank line

                var errors = new List<string>();
                var partyName = Text("partyname");
                var invoiceNumber = Text("invoiceno");
                var partyGstin = Text("partygstin").ToUpperInvariant();
                if (partyGstin == "") partyGstin = null;

                var date = ParseImportDate(CellOf("invoicedate"));
                if (date is null) errors.Add("Invoice Date is not a valid date (use dd-mm-yyyy)");
                var rate = ParseImportNumber(CellOf("gstrate"));
                if (rate is null) errors.Add("GST Rate % is not a number");
                var taxable = ParseImportNumber(CellOf("taxablevalue"));
                if (taxable is null) errors.Add("Taxable Value is not a number");
                var supplyText = Text("supplytype").ToLowerInvariant();
                SupplyType? supply = supplyText == "intra" ? SupplyType.Intra : supplyText == "inter" ? SupplyType.Inter : null;
                if (supply is null) errors.Add("Supply Type must be Intra or Inter");

                if (errors.Count == 0 && date is { } invoiceDate && rate is { } gstRate
                    && taxable is { } value && supply is { } supplyType)
                {
                    errors.AddRange(GstRules.ValidateInvoice(
                        new InvoiceInput(type, partyName, partyGstin, invoiceNumber, invoiceDate, supplyType, gstRate, value),
                        book.Year, book.Month));
                    if (errors.Count == 0)
                        rows.Add(new InvoiceRow(null, null, type, partyName, partyGstin, invoiceNumber,
                            invoiceDate, supplyType, gstRate, value));
                }

                problems.AddRange(errors.Select(e => $"{sheet.Name} row {r}: {e}"));
            }
        }

        return (rows, problems);
    }

    private static DateOnly? ParseImportDate(IXLCell? cell)
    {
        if (cell is null || cell.IsEmpty()) return null;
        if (cell.Value.IsDateTime) return DateOnly.FromDateTime(cell.GetDateTime());
        if (cell.Value.IsNumber) return DateOnly.FromDateTime(DateTime.FromOADate(cell.GetDouble()));
        return DateOnly.TryParseExact(cell.GetString().Trim(), DateFormats, CultureInfo.InvariantCulture,
            DateTimeStyles.None, out var parsed) ? parsed : null;
    }

    private static decimal? ParseImportNumber(IXLCell? cell)
    {
        if (cell is null || cell.IsEmpty()) return null;
        if (cell.Value.IsNumber) return (decimal)cell.GetDouble();
        var text = cell.GetString().Trim().Replace(",", "").TrimEnd('%');
        return decimal.TryParse(text, NumberStyles.Number, CultureInfo.InvariantCulture, out var parsed) ? parsed : null;
    }

    private async Task<BooksMonth?> LoadAccessibleAsync(Guid id)
    {
        var book = await db.BooksMonths.FirstOrDefaultAsync(b => b.Id == id);
        if (book is null || !await access.CanAccessAsync(User, book.GstRegistrationId)) return null;
        return book;
    }

    private async Task<BooksMonthDto> SummaryAsync(Guid id) =>
        (await BookMapper.ToDtosAsync(db, db.BooksMonths.AsNoTracking().Where(b => b.Id == id))).Single();

    private async Task<BookDetailDto?> DetailAsync(Guid id)
    {
        var book = await LoadAccessibleAsync(id);
        if (book is null) return null;
        var invoices = await db.Invoices.AsNoTracking()
            .Where(i => i.BooksMonthId == id)
            .OrderBy(i => i.InvoiceType).ThenBy(i => i.InvoiceDate).ThenBy(i => i.InvoiceNumber)
            .ToListAsync();
        return new BookDetailDto(await SummaryAsync(id), invoices.Select(BookMapper.ToDto).ToList());
    }

    private static void AddRowError(List<RowError> errors, int index, string message)
    {
        var existing = errors.FindIndex(e => e.Index == index);
        if (existing >= 0)
        {
            var merged = errors[existing].Errors.Append(message).ToList();
            errors[existing] = new RowError(index, merged);
        }
        else
        {
            errors.Add(new RowError(index, [message]));
        }
    }

    private static bool IsSame(Invoice current, Prepared p) =>
        current.InvoiceType == p.InvoiceType
        && current.SupplyType == p.SupplyType
        && current.InvoiceDate == p.Row.InvoiceDate
        && current.GstRate == p.GstRate
        && current.PartyName == p.PartyName
        && current.PartyGstin == p.PartyGstin
        && current.InvoiceNumber == p.InvoiceNumber
        && current.TaxableValue == p.Tax.Taxable;

    private static void Apply(Invoice inv, Prepared p)
    {
        inv.InvoiceType = p.InvoiceType;
        inv.SupplyType = p.SupplyType;
        inv.InvoiceDate = p.Row.InvoiceDate;
        inv.FinancialYear = GstRules.FinancialYearFor(p.Row.InvoiceDate);
        inv.GstRate = p.GstRate;
        inv.PartyName = p.PartyName;
        inv.PartyGstin = p.PartyGstin;
        inv.PartyKey = p.PartyKey;
        inv.InvoiceNumber = p.InvoiceNumber;
        inv.NormalizedInvoiceNumber = p.NormalizedInvoiceNumber;
        inv.TaxableValue = p.Tax.Taxable;
        inv.Cgst = p.Tax.Cgst;
        inv.Sgst = p.Tax.Sgst;
        inv.Igst = p.Tax.Igst;
        inv.Total = p.Tax.Total;
    }

    private sealed record Prepared(
        int Index,
        InvoiceRow Row,
        Invoice? Current,
        InvoiceType InvoiceType,
        SupplyType SupplyType,
        decimal GstRate,
        string PartyName,
        string? PartyGstin,
        string InvoiceNumber,
        string PartyKey,
        string NormalizedInvoiceNumber,
        TaxBreakup Tax);
}
