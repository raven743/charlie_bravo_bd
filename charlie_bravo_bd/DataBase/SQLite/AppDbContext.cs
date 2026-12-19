using charlie_bravo_bd.DataBase.SQLite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;
using System;
using System.IO;

namespace charlie_bravo_bd.DataBase.SQLite;

public class AppDbContext : DbContext
{
    public DbSet<TaxSystem> TaxSystems => Set<TaxSystem>();
    public DbSet<PaymentType> PaymentTypes => Set<PaymentType>();
    public DbSet<VatRate> VatRates => Set<VatRate>();
    public DbSet<Receipt> Receipts => Set<Receipt>();
    public DbSet<ReceiptPayment> ReceiptPayments => Set<ReceiptPayment>();
    public DbSet<ReceiptVatAmount> ReceiptVatAmounts => Set<ReceiptVatAmount>();
    public DbSet<LimitParameterType> LimitParameterTypes => Set<LimitParameterType>();
    public DbSet<ControlLimit> ControlLimits => Set<ControlLimit>();
    public DbSet<SavedReport> SavedReports => Set<SavedReport>();
    public DbSet<DailyAnalyticsView> DailyAnalytics => Set<DailyAnalyticsView>();

    public AppDbContext()
    {
    }

    public AppDbContext(DbContextOptions<AppDbContext> options) : base(options)
    {
    }

    protected override void OnConfiguring(DbContextOptionsBuilder optionsBuilder)
    {
        if (!optionsBuilder.IsConfigured)
        {
            var dbPath = Path.Combine(AppContext.BaseDirectory, "fiscal_local.db");
            optionsBuilder.UseSqlite($"Data Source={dbPath}");
        }
    }

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        var dtoConverter = new ValueConverter<DateTimeOffset, string>(
            v => v.ToString("O"),
            v => DateTimeOffset.Parse(v));

        // 1. TaxSystems
        modelBuilder.Entity<TaxSystem>(entity =>
        {
            entity.ToTable("TaxSystems");
            entity.HasKey(e => e.Code);
            entity.Property(e => e.Code).ValueGeneratedNever();
            entity.Property(e => e.CsvName).HasMaxLength(50).IsRequired();
            entity.Property(e => e.ShortName).HasMaxLength(50).IsRequired();
            entity.Property(e => e.FullName).HasMaxLength(150).IsRequired();

            entity.HasData(
                new TaxSystem { Code = 1, CsvName = "ОСН", ShortName = "ОСН", FullName = "Общая система налогообложения" },
                new TaxSystem { Code = 2, CsvName = "УСН ДОХОД", ShortName = "УСН доход", FullName = "Упрощённая система налогообложения (доход)" },
                new TaxSystem { Code = 4, CsvName = "УСН ДОХОД-РАСХОД", ShortName = "УСН доход-расход", FullName = "Упрощённая система налогообложения (доход минус расход)" },
                new TaxSystem { Code = 8, CsvName = "ЕНВД", ShortName = "ЕНВД", FullName = "Единый налог на вменённый доход (архивный код ФНС)" },
                new TaxSystem { Code = 16, CsvName = "ЕСХН", ShortName = "ЕСХН", FullName = "Единый сельскохозяйственный налог" },
                new TaxSystem { Code = 32, CsvName = "ПАТЕНТ", ShortName = "ПСН", FullName = "Патентная система налогообложения" }
            );
        });

        // 2. PaymentTypes
        modelBuilder.Entity<PaymentType>(entity =>
        {
            entity.ToTable("PaymentTypes");
            entity.HasKey(e => e.Id);
            entity.Property(e => e.Id).ValueGeneratedNever();
            entity.Property(e => e.Code).HasMaxLength(30).IsRequired();
            entity.Property(e => e.CsvColumnName).HasMaxLength(100).IsRequired();
            entity.Property(e => e.Name).HasMaxLength(100).IsRequired();

            entity.HasData(
                new PaymentType { Id = 1, Code = "cash", CsvColumnName = "Наличными", Name = "Наличными" },
                new PaymentType { Id = 2, Code = "cashless", CsvColumnName = "Безналичными", Name = "Безналичными" },
                new PaymentType { Id = 3, Code = "prepayment", CsvColumnName = "Предварительная оплата (аванс)", Name = "Предварительная оплата (аванс)" },
                new PaymentType { Id = 4, Code = "postpayment", CsvColumnName = "Последующая оплата (кредит)", Name = "Последующая оплата (кредит)" },
                new PaymentType { Id = 5, Code = "other", CsvColumnName = "Иная форма оплаты", Name = "Иная форма оплаты" }
            );
        });

        // 3. VatRates
        modelBuilder.Entity<VatRate>(entity =>
        {
            entity.ToTable("VatRates");
            entity.HasKey(e => e.Id);
            entity.Property(e => e.Id).ValueGeneratedNever();
            entity.Property(e => e.Code).HasMaxLength(20).IsRequired();
            entity.Property(e => e.CsvColumnName).HasMaxLength(50).IsRequired();
            entity.Property(e => e.Name).HasMaxLength(100).IsRequired();

            entity.HasData(
                new VatRate { Id = 1, Code = "no_vat", CsvColumnName = "Без НДС", Name = "Без НДС" },
                new VatRate { Id = 2, Code = "vat_0", CsvColumnName = "НДС 0%", Name = "НДС 0%" },
                new VatRate { Id = 3, Code = "vat_5", CsvColumnName = "НДС 5%", Name = "НДС 5%" },
                new VatRate { Id = 4, Code = "vat_7", CsvColumnName = "НДС 7%", Name = "НДС 7%" },
                new VatRate { Id = 5, Code = "vat_10", CsvColumnName = "НДС 10%", Name = "НДС 10%" },
                new VatRate { Id = 6, Code = "vat_20", CsvColumnName = "НДС 20%", Name = "НДС 20%" },
                new VatRate { Id = 7, Code = "vat_5_105", CsvColumnName = "НДС 5/105", Name = "НДС 5/105" },
                new VatRate { Id = 8, Code = "vat_7_107", CsvColumnName = "НДС 7/107", Name = "НДС 7/107" },
                new VatRate { Id = 9, Code = "vat_10_110", CsvColumnName = "НДС 10/110", Name = "НДС 10/110" },
                new VatRate { Id = 10, Code = "vat_20_120", CsvColumnName = "НДС 20/120", Name = "НДС 20/120" }
            );
        });

        // 4. Receipts
        modelBuilder.Entity<Receipt>(entity =>
        {
            entity.ToTable("Receipts");
            entity.HasKey(e => e.Id);

            entity.Property(e => e.FiscalDocType).HasMaxLength(50).IsRequired();
            entity.Property(e => e.KktRegNumber).HasMaxLength(20).IsRequired();
            entity.Property(e => e.FnNumber).HasMaxLength(20).IsRequired();
            entity.Property(e => e.Fpd).HasMaxLength(20).IsRequired();

            entity.Property(e => e.SellerName).HasMaxLength(256).IsRequired();
            entity.Property(e => e.SellerInn).HasMaxLength(12);
            entity.Property(e => e.CashboxName).HasMaxLength(150).IsRequired();
            entity.Property(e => e.CashboxComment).HasMaxLength(256);
            entity.Property(e => e.SettlementAddress).HasMaxLength(256).IsRequired();
            entity.Property(e => e.CashierName).HasMaxLength(150);
            entity.Property(e => e.CashierInn).HasMaxLength(12);

            entity.Property(e => e.IssuedAt).HasConversion(dtoConverter);
            entity.Property(e => e.CalculationMethod).HasMaxLength(100);
            entity.Property(e => e.SubjectIdTag1191).HasMaxLength(256);

            entity.Property(e => e.CustomerInn).HasMaxLength(12);
            entity.Property(e => e.CustomerName).HasMaxLength(256);
            entity.Property(e => e.FnsStatus).HasMaxLength(50).IsRequired();

            entity.HasIndex(e => new { e.FnNumber, e.FiscalDocNumber })
                  .IsUnique()
                  .HasDatabaseName("IX_Receipts_FnNumber_FiscalDocNumber");

            entity.HasIndex(e => e.IssuedAt)
                  .HasDatabaseName("IX_Receipts_IssuedAt");

            entity.HasOne(e => e.TaxSystem)
                  .WithMany(ts => ts.Receipts)
                  .HasForeignKey(e => e.TaxSystemCode)
                  .OnDelete(DeleteBehavior.Restrict);
        });

        // 5. ReceiptPayments
        modelBuilder.Entity<ReceiptPayment>(entity =>
        {
            entity.ToTable("ReceiptPayments");
            entity.HasKey(e => e.Id);

            entity.HasIndex(e => new { e.ReceiptId, e.PaymentTypeId })
                  .IsUnique()
                  .HasDatabaseName("UQ_ReceiptPayments_Receipt_Type");

            entity.HasOne(e => e.Receipt)
                  .WithMany(r => r.Payments)
                  .HasForeignKey(e => e.ReceiptId)
                  .OnDelete(DeleteBehavior.Cascade);

            entity.HasOne(e => e.PaymentType)
                  .WithMany(pt => pt.ReceiptPayments)
                  .HasForeignKey(e => e.PaymentTypeId)
                  .OnDelete(DeleteBehavior.Restrict);
        });

        // 6. ReceiptVatAmounts
        modelBuilder.Entity<ReceiptVatAmount>(entity =>
        {
            entity.ToTable("ReceiptVatAmounts");
            entity.HasKey(e => e.Id);

            entity.HasIndex(e => new { e.ReceiptId, e.VatRateId })
                  .IsUnique()
                  .HasDatabaseName("UQ_ReceiptVatAmounts_Receipt_Rate");

            entity.HasOne(e => e.Receipt)
                  .WithMany(r => r.VatAmounts)
                  .HasForeignKey(e => e.ReceiptId)
                  .OnDelete(DeleteBehavior.Cascade);

            entity.HasOne(e => e.VatRate)
                  .WithMany(vr => vr.ReceiptVatAmounts)
                  .HasForeignKey(e => e.VatRateId)
                  .OnDelete(DeleteBehavior.Restrict);
        });

        // 7. LimitParameterTypes
        modelBuilder.Entity<LimitParameterType>(entity =>
        {
        entity.ToTable("LimitParameterTypes", t =>
        {
            t.HasCheckConstraint("CK_LimitParameterTypes_UnitType", "UnitType IN ('KOPECKS', 'PERCENT', 'COUNT')");
        });

        entity.HasKey(e => e.Id);
        entity.Property(e => e.Id).ValueGeneratedNever();
        entity.Property(e => e.Code).HasMaxLength(50).IsRequired();
        entity.HasIndex(e => e.Code).IsUnique();
        entity.Property(e => e.Name).HasMaxLength(150).IsRequired();
        entity.Property(e => e.UnitType).HasMaxLength(20).IsRequired();
        entity.Property(e => e.Description).HasMaxLength(500);

        entity.HasData(
            new LimitParameterType { Id = 1, Code = "MAX_REVENUE_YEAR", Name = "Годовой лимит выручки по СНО", UnitType = "KOPECKS", Description = "Предельный доход для сохранения права на спецрежим" },
new LimitParameterType { Id = 2, Code = "MAX_SINGLE_RECEIPT", Name = "Лимит суммы одного чека", UnitType = "KOPECKS", Description = "Порог для контроля крупных операций / расчетов наличными" },
new LimitParameterType { Id = 3, Code = "MAX_REFUND_SHARE", Name = "Допустимая доля возвратов", UnitType = "PERCENT", Description = "Максимальный процент возвратов от общей выручки за период" },
new LimitParameterType { Id = 4, Code = "MAX_CASH_SHARE", Name = "Порог доли наличных расчетов", UnitType = "PERCENT", Description = "Контроль доли наличной оплаты в общем обороте" }
);
        });
        // 8. ControlLimits
        modelBuilder.Entity<ControlLimit>(entity =>
        {
            entity.ToTable("ControlLimits", t =>
            {
                t.HasCheckConstraint("CK_ControlLimits_ValidPeriod", "ValidTo IS NULL OR ValidTo >= ValidFrom");
                t.HasCheckConstraint("CK_ControlLimits_SingleValue", "(AmountKopecks IS NOT NULL AND DecimalValue IS NULL) OR (AmountKopecks IS NULL AND DecimalValue IS NOT NULL)");
            });

            entity.HasKey(e => e.Id);
            entity.Property(e => e.SellerInn).HasMaxLength(12);
            entity.Property(e => e.DecimalValue).HasConversion<double?>();
            entity.Property(e => e.ValidFrom).HasConversion(dtoConverter);
            entity.Property(e => e.ValidTo).HasConversion(dtoConverter);
            entity.Property(e => e.IsActive).HasDefaultValue(true);
            entity.Property(e => e.Comment).HasMaxLength(256);
            entity.Property(e => e.CreatedAt)
                  .HasConversion(dtoConverter)
                  .HasDefaultValueSql("strftime('%Y-%m-%dT%H:%M:%SZ', 'now')");

            entity.HasIndex(e => new { e.ParameterTypeId, e.IsActive, e.ValidFrom, e.ValidTo })
                  .HasDatabaseName("IX_ControlLimits_Param_Period");

            entity.HasOne(e => e.ParameterType)
                  .WithMany(pt => pt.ControlLimits)
                  .HasForeignKey(e => e.ParameterTypeId)
                  .OnDelete(DeleteBehavior.Restrict);

            entity.HasOne(e => e.TaxSystem)
                  .WithMany(ts => ts.ControlLimits)
                  .HasForeignKey(e => e.TaxSystemCode)
                  .OnDelete(DeleteBehavior.Restrict);

            entity.HasOne(e => e.PaymentType)
                  .WithMany(pt => pt.ControlLimits)
                  .HasForeignKey(e => e.PaymentTypeId)
                  .OnDelete(DeleteBehavior.Restrict);

            entity.HasData(new ControlLimit
            {
                Id = 1,
                ParameterTypeId = 2,
                SellerInn = null,
                TaxSystemCode = null,
                PaymentTypeId = 1,
                AmountKopecks = 10_000_000,
                DecimalValue = null,
                ValidFrom = new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.FromHours(2)),
                ValidTo = null,
                IsActive = true,
                Comment = "Лимит расчетов наличными по одному договору/чеку",
                CreatedAt = new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero)
            });
        });

        // 9. SavedReports
        modelBuilder.Entity<SavedReport>(entity =>
        {
            entity.ToTable("SavedReports");
            entity.HasKey(e => e.Id);
            entity.Property(e => e.Title).HasMaxLength(200).IsRequired();
            entity.Property(e => e.SellerName).HasMaxLength(256);
            entity.Property(e => e.CreatedAt)
                  .HasConversion(dtoConverter)
                  .HasDefaultValueSql("strftime('%Y-%m-%dT%H:%M:%SZ', 'now')");
            entity.Property(e => e.LimitExceeded).HasDefaultValue(false);
            entity.Property(e => e.Notes).HasMaxLength(500);

            entity.HasOne(e => e.TaxSystem)
                  .WithMany(ts => ts.SavedReports)
                  .HasForeignKey(e => e.TaxSystemCode)
                  .OnDelete(DeleteBehavior.Restrict);
        });

        // 10. Представление vw_DailyAnalytics (только для чтения)
        modelBuilder.Entity<DailyAnalyticsView>(entity =>
        {
            entity.HasNoKey();
            entity.ToView("vw_DailyAnalytics");
        });

    }
}