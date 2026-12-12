using KirubaGST.Domain;
using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;

namespace KirubaGST.Infrastructure;

public class AppDbContext(DbContextOptions<AppDbContext> options) : IdentityDbContext<ApplicationUser>(options)
{
    public DbSet<Client> Clients => Set<Client>();
    public DbSet<GstRegistration> GstRegistrations => Set<GstRegistration>();
    public DbSet<BooksMonth> BooksMonths => Set<BooksMonth>();
    public DbSet<Invoice> Invoices => Set<Invoice>();
    public DbSet<StaffAssignment> StaffAssignments => Set<StaffAssignment>();
    public DbSet<AuditLog> AuditLogs => Set<AuditLog>();

    protected override void OnModelCreating(ModelBuilder b)
    {
        base.OnModelCreating(b);

        b.Entity<ApplicationUser>(e =>
        {
            e.Property(x => x.FullName).HasMaxLength(200);
        });

        b.Entity<Client>(e =>
        {
            e.Property(x => x.ClientCode).HasMaxLength(20);
            e.HasIndex(x => x.ClientCode).IsUnique();
            e.Property(x => x.BusinessName).HasMaxLength(200);
            e.Property(x => x.Status).HasConversion<string>().HasMaxLength(20);
            e.Property(x => x.State).HasMaxLength(100);
            e.Property(x => x.Pan).HasMaxLength(10);
            e.Property(x => x.Email).HasMaxLength(200);
            e.Property(x => x.Mobile).HasMaxLength(20);
            e.Property(x => x.CreatedBy).HasMaxLength(256);
            e.Property(x => x.UpdatedBy).HasMaxLength(256);
            e.HasMany(x => x.Registrations).WithOne(r => r.Client)
                .HasForeignKey(r => r.ClientId).OnDelete(DeleteBehavior.Restrict);
        });

        b.Entity<GstRegistration>(e =>
        {
            e.Property(x => x.Gstin).HasMaxLength(15);
            e.HasIndex(x => x.Gstin).IsUnique();
            e.Property(x => x.LegalName).HasMaxLength(200);
            e.Property(x => x.StateCode).HasMaxLength(2);
            e.Property(x => x.RegistrationType).HasConversion<string>().HasMaxLength(20);
            e.Property(x => x.FilingFrequency).HasConversion<string>().HasMaxLength(20);
        });

        b.Entity<BooksMonth>(e =>
        {
            e.Property(x => x.FinancialYear).HasMaxLength(7);
            e.Property(x => x.Status).HasConversion<string>().HasMaxLength(20);
            e.Property(x => x.ReopenReason).HasMaxLength(500);
            e.Property(x => x.LockedBy).HasMaxLength(256);
            e.HasIndex(x => new { x.GstRegistrationId, x.Year, x.Month }).IsUnique();
            e.HasOne<GstRegistration>().WithMany()
                .HasForeignKey(x => x.GstRegistrationId).OnDelete(DeleteBehavior.Restrict);
        });

        b.Entity<Invoice>(e =>
        {
            e.Property(x => x.InvoiceType).HasConversion<string>().HasMaxLength(20);
            e.Property(x => x.SupplyType).HasConversion<string>().HasMaxLength(20);
            e.Property(x => x.Status).HasConversion<string>().HasMaxLength(20);
            e.Property(x => x.PartyName).HasMaxLength(200);
            e.Property(x => x.PartyGstin).HasMaxLength(15);
            e.Property(x => x.PartyKey).HasMaxLength(220);
            e.Property(x => x.InvoiceNumber).HasMaxLength(50);
            e.Property(x => x.NormalizedInvoiceNumber).HasMaxLength(50);
            e.Property(x => x.FinancialYear).HasMaxLength(7);
            e.Property(x => x.CreatedBy).HasMaxLength(256);
            e.Property(x => x.UpdatedBy).HasMaxLength(256);
            e.Property(x => x.VerifiedBy).HasMaxLength(256);

            e.Property(x => x.GstRate).HasPrecision(5, 2);
            e.Property(x => x.TaxableValue).HasPrecision(18, 2);
            e.Property(x => x.Cgst).HasPrecision(18, 2);
            e.Property(x => x.Sgst).HasPrecision(18, 2);
            e.Property(x => x.Igst).HasPrecision(18, 2);
            e.Property(x => x.Total).HasPrecision(18, 2);

            e.Property(x => x.Version).IsConcurrencyToken();

            // Duplicate guard: same registration, type, supplier (purchases), number and financial year.
            e.HasIndex(x => new { x.GstRegistrationId, x.InvoiceType, x.PartyKey, x.NormalizedInvoiceNumber, x.FinancialYear })
                .IsUnique()
                .HasDatabaseName("UX_Invoices_Duplicate");
            e.HasIndex(x => new { x.BooksMonthId, x.InvoiceType });
            e.HasIndex(x => new { x.GstRegistrationId, x.FinancialYear });

            e.HasOne<GstRegistration>().WithMany()
                .HasForeignKey(x => x.GstRegistrationId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<BooksMonth>().WithMany()
                .HasForeignKey(x => x.BooksMonthId).OnDelete(DeleteBehavior.Restrict);
        });

        b.Entity<StaffAssignment>(e =>
        {
            e.Property(x => x.UserId).HasMaxLength(450);
            e.HasIndex(x => new { x.UserId, x.GstRegistrationId }).IsUnique();
            e.HasOne<GstRegistration>().WithMany()
                .HasForeignKey(x => x.GstRegistrationId).OnDelete(DeleteBehavior.Cascade);
        });

        b.Entity<AuditLog>(e =>
        {
            e.Property(x => x.UserName).HasMaxLength(256);
            e.Property(x => x.Action).HasMaxLength(50);
            e.Property(x => x.EntityType).HasMaxLength(50);
            e.Property(x => x.EntityId).HasMaxLength(100);
            e.Property(x => x.Details).HasColumnType("text");
            e.HasIndex(x => x.TimestampUtc);
        });
    }
}
