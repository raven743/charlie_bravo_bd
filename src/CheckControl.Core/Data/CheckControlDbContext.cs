using CheckControl.Core.Models;
using Microsoft.EntityFrameworkCore;

namespace CheckControl.Core.Data;

/// <summary>
/// Контекст EF Core. Схема БД:
/// ImportPackages (1) ──&lt; Receipts (1) ──&lt; SourceRequisites,
/// ImportPackages (1) ──&lt; RowLogs (журнал результатов обработки строк).
/// </summary>
public class CheckControlDbContext : DbContext
{
    public CheckControlDbContext(DbContextOptions<CheckControlDbContext> options)
        : base(options)
    {
    }

    /// <summary>Импортированные файлы/пакеты.</summary>
    public DbSet<ImportPackage> Packages => Set<ImportPackage>();

    /// <summary>Чеки (фискальные документы).</summary>
    public DbSet<Receipt> Receipts => Set<Receipt>();

    /// <summary>Исходные реквизиты чеков.</summary>
    public DbSet<SourceRequisite> SourceRequisites => Set<SourceRequisite>();

    /// <summary>Журнал результатов обработки строк.</summary>
    public DbSet<RowLog> RowLogs => Set<RowLog>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<ImportPackage>(e =>
        {
            e.ToTable("ImportPackages");
            e.HasKey(x => x.Id);

            e.Property(x => x.FileName).IsRequired().HasMaxLength(260);
            e.Property(x => x.FileHash).IsRequired().HasMaxLength(64);
            e.Property(x => x.SourceName).IsRequired().HasMaxLength(200);
            e.Property(x => x.ErrorMessage).HasMaxLength(4000);
            e.Property(x => x.Comment).HasMaxLength(1000);

            // Перечисления храним строками — таблицы читаются без справочников.
            e.Property(x => x.Format).HasConversion<string>().HasMaxLength(8);
            e.Property(x => x.Status).HasConversion<string>().HasMaxLength(32);

            // Один и тот же файл нельзя импортировать дважды.
            e.HasIndex(x => x.FileHash).IsUnique().HasDatabaseName("UX_ImportPackages_FileHash");
            e.HasIndex(x => x.ImportedAt).HasDatabaseName("IX_ImportPackages_ImportedAt");
        });

        modelBuilder.Entity<Receipt>(e =>
        {
            e.ToTable("Receipts");
            e.HasKey(x => x.Id);

            e.Property(x => x.CheckUid).IsRequired().HasMaxLength(64);
            e.Property(x => x.FiscalSign).IsRequired().HasMaxLength(20);
            e.Property(x => x.FiscalDriveNumber).IsRequired().HasMaxLength(20);
            e.Property(x => x.RegistrationNumber).IsRequired().HasMaxLength(20);
            e.Property(x => x.TaxpayerInn).IsRequired().HasMaxLength(12);
            e.Property(x => x.TaxpayerName).HasMaxLength(300);
            e.Property(x => x.TaxationSystem).HasMaxLength(100);
            e.Property(x => x.ValidationMessage).HasMaxLength(1000);
            e.Property(x => x.RowHash).IsRequired().HasMaxLength(64);

            e.Property(x => x.OperationType).HasConversion<string>().HasMaxLength(24);
            e.Property(x => x.ValidationStatus).HasConversion<string>().HasMaxLength(16);

            e.Property(x => x.TotalSum).HasPrecision(18, 2);
            e.Property(x => x.CashSum).HasPrecision(18, 2);
            e.Property(x => x.ElectronicSum).HasPrecision(18, 2);
            e.Property(x => x.VatSum).HasPrecision(18, 2);

            e.HasOne(x => x.ImportPackage)
                .WithMany(p => p.Receipts)
                .HasForeignKey(x => x.ImportPackageId)
                .OnDelete(DeleteBehavior.Cascade)
                .HasConstraintName("FK_Receipts_ImportPackages");

            // Уникальный идентификатор чека — основа выявления повторного импорта.
            e.HasIndex(x => x.CheckUid).IsUnique().HasDatabaseName("UX_Receipts_CheckUid");
            e.HasIndex(x => x.ImportPackageId).HasDatabaseName("IX_Receipts_ImportPackageId");
            e.HasIndex(x => x.SettlementDate).HasDatabaseName("IX_Receipts_SettlementDate");
            e.HasIndex(x => new { x.FiscalDriveNumber, x.FiscalDocumentNumber })
                .HasDatabaseName("IX_Receipts_FN_FD");
            e.HasIndex(x => x.TaxpayerInn).HasDatabaseName("IX_Receipts_TaxpayerInn");
            e.HasIndex(x => x.RowHash).HasDatabaseName("IX_Receipts_RowHash");
        });

        modelBuilder.Entity<SourceRequisite>(e =>
        {
            e.ToTable("SourceRequisites");
            e.HasKey(x => x.Id);

            e.Property(x => x.FieldName).IsRequired().HasMaxLength(200);
            e.Property(x => x.FieldValue).HasMaxLength(2000);
            e.Property(x => x.DataType).IsRequired().HasMaxLength(20);
            e.Property(x => x.SourceFile).HasMaxLength(260);
            e.Property(x => x.Comment).HasMaxLength(500);

            e.HasOne(x => x.Receipt)
                .WithMany(r => r.Requisites)
                .HasForeignKey(x => x.ReceiptId)
                .OnDelete(DeleteBehavior.Cascade)
                .HasConstraintName("FK_SourceRequisites_Receipts");

            e.HasIndex(x => x.ReceiptId).HasDatabaseName("IX_SourceRequisites_ReceiptId");
            e.HasIndex(x => x.FieldName).HasDatabaseName("IX_SourceRequisites_FieldName");
        });

        modelBuilder.Entity<RowLog>(e =>
        {
            e.ToTable("RowLogs");
            e.HasKey(x => x.Id);

            e.Property(x => x.Status).HasConversion<string>().HasMaxLength(16);
            e.Property(x => x.IssueType).HasConversion<string>().HasMaxLength(24);
            e.Property(x => x.Message).HasMaxLength(1000);
            e.Property(x => x.CheckUid).HasMaxLength(64);
            e.Property(x => x.SourceFile).IsRequired().HasMaxLength(260);

            e.HasOne(x => x.ImportPackage)
                .WithMany(p => p.RowLogs)
                .HasForeignKey(x => x.ImportPackageId)
                .OnDelete(DeleteBehavior.Cascade)
                .HasConstraintName("FK_RowLogs_ImportPackages");

            e.HasIndex(x => x.ImportPackageId).HasDatabaseName("IX_RowLogs_ImportPackageId");
            e.HasIndex(x => x.Status).HasDatabaseName("IX_RowLogs_Status");
            e.HasIndex(x => x.IssueType).HasDatabaseName("IX_RowLogs_IssueType");
        });
    }
}
