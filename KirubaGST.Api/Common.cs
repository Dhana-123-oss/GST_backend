using System.Security.Claims;
using KirubaGST.Domain;
using Microsoft.AspNetCore.Mvc;

namespace KirubaGST.Api;

public static class ClaimsExtensions
{
    public static string UserId(this ClaimsPrincipal user) =>
        user.FindFirst(ClaimTypes.NameIdentifier)?.Value ?? "";

    public static string UserName(this ClaimsPrincipal user) =>
        user.Identity?.Name ?? "unknown";
}

public static class UserDtos
{
    public static async Task<UserDto> ToDto(Microsoft.AspNetCore.Identity.UserManager<KirubaGST.Infrastructure.ApplicationUser> users, KirubaGST.Infrastructure.ApplicationUser user) =>
        new(user.Id, user.UserName ?? "", user.FullName, user.IsActive, (await users.GetRolesAsync(user)).ToList());
}

public record ApiError(string Message, IReadOnlyList<RowError>? RowErrors = null);

public record RowError(int Index, IReadOnlyList<string> Errors);

public static class ApiResults
{
    public static IActionResult Problem(int status, string message) =>
        new ObjectResult(new ApiError(message)) { StatusCode = status };
}

public record LoginRequest(string UserName, string Password);

public record LoginResponse(string Token, DateTime ExpiresAtUtc, UserDto User);

public record UserDto(string Id, string UserName, string FullName, bool IsActive, IReadOnlyList<string> Roles);

public record CreateUserRequest(string UserName, string FullName, string Password, string Role);

public record UpdateUserRequest(string FullName, bool IsActive, string Role);

public record ResetPasswordRequest(string NewPassword);

public record ChangePasswordRequest(string CurrentPassword, string NewPassword);

public record AssignmentsRequest(IReadOnlyList<Guid> RegistrationIds);

public record ClientRequest(
    string ClientCode,
    string BusinessName,
    string? ProprietorName,
    string? BusinessCategory,
    string? Pan,
    string? Mobile,
    string? Email,
    string? Address,
    string State,
    ClientStatus Status,
    DateOnly RegistrationDate);

public record ClientDto(
    Guid Id,
    string ClientCode,
    string BusinessName,
    string? ProprietorName,
    string? BusinessCategory,
    string? Pan,
    string? Mobile,
    string? Email,
    string? Address,
    string State,
    ClientStatus Status,
    DateOnly RegistrationDate);

public record RegistrationRequest(
    Guid ClientId,
    string Gstin,
    string LegalName,
    RegistrationType RegistrationType,
    FilingFrequency FilingFrequency,
    bool IsActive);

public record RegistrationDto(
    Guid Id,
    Guid ClientId,
    string ClientName,
    string ClientCode,
    string Gstin,
    string LegalName,
    string StateCode,
    RegistrationType RegistrationType,
    FilingFrequency FilingFrequency,
    bool IsActive);

public record OpenBooksRequest(Guid RegistrationId, int Year, int Month);

public record BooksMonthDto(
    Guid Id,
    Guid RegistrationId,
    int Year,
    int Month,
    string FinancialYear,
    BooksMonthStatus Status,
    string? ReopenReason,
    int DraftCount,
    int VerifiedCount,
    decimal PurchaseTaxable,
    decimal PurchaseGst,
    decimal SalesTaxable,
    decimal SalesGst);

public record InvoiceRow(
    Guid? Id,
    int? Version,
    InvoiceType InvoiceType,
    string PartyName,
    string? PartyGstin,
    string InvoiceNumber,
    DateOnly InvoiceDate,
    SupplyType SupplyType,
    decimal GstRate,
    decimal TaxableValue);

public record SaveInvoicesRequest(IReadOnlyList<InvoiceRow> Rows);

public record SaveInvoicesResult(int Created, int Updated, int Unchanged, IReadOnlyList<InvoiceDto> Invoices);

public record ImportInvoicesResult(IReadOnlyList<InvoiceRow> Rows);

public record InvoiceDto(
    Guid Id,
    Guid BooksMonthId,
    InvoiceType InvoiceType,
    string PartyName,
    string? PartyGstin,
    string InvoiceNumber,
    DateOnly InvoiceDate,
    string FinancialYear,
    SupplyType SupplyType,
    decimal GstRate,
    decimal TaxableValue,
    decimal Cgst,
    decimal Sgst,
    decimal Igst,
    decimal Total,
    InvoiceStatus Status,
    int Version,
    string CreatedBy,
    string UpdatedBy,
    string? VerifiedBy);

public record IdsRequest(IReadOnlyList<Guid> Ids);

public record ReopenRequest(string Reason);

public record DashboardDto(
    int Registrations,
    int BooksOpen,
    int BooksInReview,
    int BooksLocked,
    int DraftInvoices,
    int VerifiedInvoices,
    IReadOnlyList<DashboardBooksRow> Recent);

public record DashboardBooksRow(
    Guid BooksMonthId,
    Guid RegistrationId,
    string LegalName,
    string Gstin,
    int Year,
    int Month,
    BooksMonthStatus Status,
    int DraftCount);

public record AuditDto(long Id, DateTime TimestampUtc, string UserName, string Action, string EntityType, string EntityId, string? Details);
