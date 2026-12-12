namespace KirubaGST.Domain;

public enum ClientStatus { Active, Inactive }
public enum RegistrationType { Regular, Composition }
public enum FilingFrequency { Monthly, Quarterly }
public enum InvoiceType { Purchase, Sales }
public enum SupplyType { Intra, Inter }
public enum InvoiceStatus { Draft, Verified }
public enum BooksMonthStatus { Open, InReview, Locked }

public abstract class Auditable
{
    public string CreatedBy { get; set; } = "";
    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;
    public string UpdatedBy { get; set; } = "";
    public DateTime UpdatedAtUtc { get; set; } = DateTime.UtcNow;
}

public class Client : Auditable
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string ClientCode { get; set; } = "";
    public string BusinessName { get; set; } = "";
    public string? ProprietorName { get; set; }
    public string? BusinessCategory { get; set; }
    public string? Pan { get; set; }
    public string? Mobile { get; set; }
    public string? Email { get; set; }
    public string? Address { get; set; }
    public string State { get; set; } = "Tamil Nadu";
    public ClientStatus Status { get; set; } = ClientStatus.Active;
    public DateOnly RegistrationDate { get; set; }
    public List<GstRegistration> Registrations { get; set; } = new();
}

public class GstRegistration : Auditable
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid ClientId { get; set; }
    public Client? Client { get; set; }
    public string Gstin { get; set; } = "";
    public string LegalName { get; set; } = "";
    public string StateCode { get; set; } = "";
    public RegistrationType RegistrationType { get; set; } = RegistrationType.Regular;
    public FilingFrequency FilingFrequency { get; set; } = FilingFrequency.Monthly;
    public bool IsActive { get; set; } = true;
}

/// <summary>One books month (e.g. Nov-2026) for one GST registration.</summary>
public class BooksMonth : Auditable
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid GstRegistrationId { get; set; }
    public int Year { get; set; }
    public int Month { get; set; }
    public string FinancialYear { get; set; } = "";
    public BooksMonthStatus Status { get; set; } = BooksMonthStatus.Open;
    public string? LockedBy { get; set; }
    public DateTime? LockedAtUtc { get; set; }
    public string? ReopenReason { get; set; }
}

public class Invoice : Auditable
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid GstRegistrationId { get; set; }
    public Guid BooksMonthId { get; set; }
    public InvoiceType InvoiceType { get; set; }
    public string PartyName { get; set; } = "";
    public string? PartyGstin { get; set; }
    /// <summary>Supplier identity for purchases (GSTIN or name). Empty for sales. Used for duplicate detection.</summary>
    public string PartyKey { get; set; } = "";
    public string InvoiceNumber { get; set; } = "";
    public string NormalizedInvoiceNumber { get; set; } = "";
    public DateOnly InvoiceDate { get; set; }
    public string FinancialYear { get; set; } = "";
    public SupplyType SupplyType { get; set; }
    public decimal GstRate { get; set; }
    public decimal TaxableValue { get; set; }
    public decimal Cgst { get; set; }
    public decimal Sgst { get; set; }
    public decimal Igst { get; set; }
    public decimal Total { get; set; }
    public InvoiceStatus Status { get; set; } = InvoiceStatus.Draft;
    /// <summary>Optimistic concurrency version.</summary>
    public int Version { get; set; } = 1;
    public string? VerifiedBy { get; set; }
    public DateTime? VerifiedAtUtc { get; set; }
}

public class StaffAssignment
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string UserId { get; set; } = "";
    public Guid GstRegistrationId { get; set; }
}

public class AuditLog
{
    public long Id { get; set; }
    public DateTime TimestampUtc { get; set; } = DateTime.UtcNow;
    public string UserName { get; set; } = "";
    public string Action { get; set; } = "";
    public string EntityType { get; set; } = "";
    public string EntityId { get; set; } = "";
    public string? Details { get; set; }
}
