using CheckControl.Core.Models;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;

namespace CheckControl.Core.Data;

/// <summary>
/// Контекст EF Core. Схема соответствует единой ER-диаграмме v2:
/// import_packages → import_logs → row_logs,
/// import_packages → receipts → source_requisites,
/// receipts → tax_checks, analytics_reports ↔ receipts (report_receipts).
/// </summary>
public class CheckControlDbContext : DbContext
{
    private static readonly ValueConverter<FileFormat, string> FormatConverter = new(
        value => value == FileFormat.Csv ? "CSV" : value == FileFormat.Xml ? "XML" : "XLSX",
        value => value == "CSV" ? FileFormat.Csv : value == "XML" ? FileFormat.Xml : FileFormat.Xlsx);

    private static readonly ValueConverter<RowStatus, string> RowStatusConverter = new(
        value => value == RowStatus.Success ? "OK" : value.ToString(),
        value => RowStatusFromDb(value));

    private static readonly ValueConverter<OperationType, string> OperationConverter = new(
        value => OperationToDb(value),
        value => OperationFromDb(value));

    private static RowStatus RowStatusFromDb(string value) => value switch
    {
        "OK" or "Success" => RowStatus.Success,
        "Warning" => RowStatus.Warning,
        "Error" => RowStatus.Error,
        _ => RowStatus.Error
    };

    private static string OperationToDb(OperationType value) => value switch
    {
        OperationType.Income => "Приход",
        OperationType.IncomeRefund => "Возврат прихода",
        OperationType.Expense => "Расход",
        OperationType.ExpenseRefund => "Возврат расхода",
        _ => value.ToString()
    };

    private static OperationType OperationFromDb(string value) => value switch
    {
        "Приход" or "Income" => OperationType.Income,
        "Возврат прихода" or "IncomeRefund" => OperationType.IncomeRefund,
        "Расход" or "Expense" => OperationType.Expense,
        "Возврат расхода" or "ExpenseRefund" => OperationType.ExpenseRefund,
        _ => OperationType.Income
    };

    public CheckControlDbContext(DbContextOptions<CheckControlDbContext> options)
        : base(options)
    {
    }

    /// <summary>Импортированные файлы/пакеты (ER: import_packages).</summary>
    public DbSet<ImportPackage> Packages => Set<ImportPackage>();

    /// <summary>События импорта (ER: import_logs).</summary>
    public DbSet<ImportLog> ImportLogs => Set<ImportLog>();

    /// <summary>Журнал результатов обработки строк (ER: row_logs).</summary>
    public DbSet<RowLog> RowLogs => Set<RowLog>();

    /// <summary>Чеки (ER: receipts).</summary>
    public DbSet<Receipt> Receipts => Set<Receipt>();

    /// <summary>Исходные реквизиты чеков (ER: source_requisites).</summary>
    public DbSet<SourceRequisite> SourceRequisites => Set<SourceRequisite>();

    /// <summary>Проверки СНО и НДС (ER: tax_checks).</summary>
    public DbSet<TaxCheck> TaxChecks => Set<TaxCheck>();

    /// <summary>Сохранённые аналитические отчёты (ER: analytics_reports).</summary>
    public DbSet<AnalyticsReport> AnalyticsReports => Set<AnalyticsReport>();

    /// <summary>Связь отчётов и чеков (ER: report_receipts).</summary>
    public DbSet<ReportReceipt> ReportReceipts => Set<ReportReceipt>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<ImportPackage>(e =>
        {
            e.ToTable("import_packages");
            e.HasKey(x => x.Id);

            e.Property(x => x.Id).HasColumnName("id");
            e.Property(x => x.FileName).HasColumnName("file_name").IsRequired().HasMaxLength(260);
            e.Property(x => x.Format).HasColumnName("format").HasConversion(FormatConverter).HasMaxLength(8);
            e.Property(x => x.FileSizeBytes).HasColumnName("file_size_bytes");
            e.Property(x => x.FileHash).HasColumnName("file_hash").IsRequired().HasMaxLength(64);
            e.Property(x => x.ImportedAt).HasColumnName("imported_at");
            e.Property(x => x.SourceName).HasColumnName("source_name").IsRequired().HasMaxLength(200);
            e.Property(x => x.PeriodFrom).HasColumnName("period_from");
            e.Property(x => x.PeriodTo).HasColumnName("period_to");
            e.Property(x => x.TotalRecords).HasColumnName("total_rows");
            e.Property(x => x.ImportedRecords).HasColumnName("imported_rows");
            e.Property(x => x.RejectedRecords).HasColumnName("rejected_rows");
            e.Property(x => x.SuccessRecords).HasColumnName("success_rows");
            e.Property(x => x.WarningRecords).HasColumnName("warning_rows");
            e.Property(x => x.ErrorRecords).HasColumnName("error_rows");
            e.Property(x => x.DuplicateRecords).HasColumnName("duplicate_rows");
            e.Property(x => x.Status).HasColumnName("status").HasConversion<string>().HasMaxLength(32);
            e.Property(x => x.ErrorMessage).HasColumnName("error_message").HasMaxLength(4000);
            e.Property(x => x.Comment).HasColumnName("comment").HasMaxLength(1000);

            // Один и тот же файл нельзя импортировать дважды.
            e.HasIndex(x => x.FileHash).IsUnique().HasDatabaseName("ux_import_packages_file_hash");
            e.HasIndex(x => x.ImportedAt).HasDatabaseName("ix_import_packages_imported_at");
        });

        modelBuilder.Entity<ImportLog>(e =>
        {
            e.ToTable("import_logs");
            e.HasKey(x => x.Id);

            e.Property(x => x.Id).HasColumnName("id");
            e.Property(x => x.ImportPackageId).HasColumnName("package_id");
            e.Property(x => x.EventTime).HasColumnName("event_time");
            e.Property(x => x.Level).HasColumnName("level").HasConversion<string>().HasMaxLength(16);
            e.Property(x => x.Stage).HasColumnName("stage").HasConversion<string>().HasMaxLength(16);
            e.Property(x => x.OperatorUser).HasColumnName("operator_user").IsRequired().HasMaxLength(100);
            e.Property(x => x.Summary).HasColumnName("summary").HasMaxLength(1000);

            e.HasOne(x => x.ImportPackage)
                .WithMany(p => p.ImportLogs)
                .HasForeignKey(x => x.ImportPackageId)
                .OnDelete(DeleteBehavior.Cascade)
                .HasConstraintName("fk_import_logs_import_packages");

            e.HasIndex(x => x.ImportPackageId).HasDatabaseName("ix_import_logs_package_id");
            e.HasIndex(x => x.EventTime).HasDatabaseName("ix_import_logs_event_time");
        });

        modelBuilder.Entity<RowLog>(e =>
        {
            e.ToTable("row_logs");
            e.HasKey(x => x.Id);

            e.Property(x => x.Id).HasColumnName("id");
            e.Property(x => x.ImportLogId).HasColumnName("import_log_id");
            e.Property(x => x.ImportPackageId).HasColumnName("package_id");
            e.Property(x => x.SourceLine).HasColumnName("line_number");
            e.Property(x => x.RawSnippet).HasColumnName("raw_snippet").HasMaxLength(1000);
            e.Property(x => x.Status).HasColumnName("status").HasConversion(RowStatusConverter).HasMaxLength(16);
            e.Property(x => x.IssueType).HasColumnName("issue_type").HasConversion<string>().HasMaxLength(24);
            e.Property(x => x.Message).HasColumnName("message").HasMaxLength(1000);
            e.Property(x => x.CheckUid).HasColumnName("check_uid").HasMaxLength(64);
            e.Property(x => x.SourceFile).HasColumnName("source_file").IsRequired().HasMaxLength(260);

            e.HasOne(x => x.ImportLog)
                .WithMany(l => l.RowLogs)
                .HasForeignKey(x => x.ImportLogId)
                .OnDelete(DeleteBehavior.Cascade)
                .HasConstraintName("fk_row_logs_import_logs");

            e.HasOne(x => x.ImportPackage)
                .WithMany(p => p.RowLogs)
                .HasForeignKey(x => x.ImportPackageId)
                .OnDelete(DeleteBehavior.Cascade)
                .HasConstraintName("fk_row_logs_import_packages");

            e.HasIndex(x => x.ImportPackageId).HasDatabaseName("ix_row_logs_package_id");
            e.HasIndex(x => x.ImportLogId).HasDatabaseName("ix_row_logs_import_log_id");
            e.HasIndex(x => x.Status).HasDatabaseName("ix_row_logs_status");
            e.HasIndex(x => x.IssueType).HasDatabaseName("ix_row_logs_issue_type");
        });

        modelBuilder.Entity<Receipt>(e =>
        {
            e.ToTable("receipts");
            e.HasKey(x => x.Id);

            e.Property(x => x.Id).HasColumnName("id");
            e.Property(x => x.ImportPackageId).HasColumnName("package_id");
            e.Property(x => x.CheckUid).HasColumnName("check_uid").IsRequired().HasMaxLength(64);
            e.Property(x => x.FiscalDocumentNumber).HasColumnName("fd_number");
            e.Property(x => x.FiscalSign).HasColumnName("fpd_sign").IsRequired().HasMaxLength(20);
            e.Property(x => x.FiscalDriveNumber).HasColumnName("fn_number").IsRequired().HasMaxLength(20);
            e.Property(x => x.RegistrationNumber).HasColumnName("kkt_reg_number").IsRequired().HasMaxLength(20);
            e.Property(x => x.TaxpayerInn).HasColumnName("inn").IsRequired().HasMaxLength(12);
            e.Property(x => x.TaxpayerName).HasColumnName("taxpayer_name").HasMaxLength(300);
            e.Property(x => x.SettlementDate).HasColumnName("settlement_date");
            e.Property(x => x.OperationType).HasColumnName("operation_type").HasConversion(OperationConverter).HasMaxLength(24);
            e.Property(x => x.TotalSum).HasColumnName("total_sum").HasPrecision(18, 2);
            e.Property(x => x.CashSum).HasColumnName("cash_sum").HasPrecision(18, 2);
            e.Property(x => x.ElectronicSum).HasColumnName("electronic_sum").HasPrecision(18, 2);
            e.Property(x => x.VatSum).HasColumnName("vat_sum").HasPrecision(18, 2);
            e.Property(x => x.TaxationSystem).HasColumnName("taxation_system").HasMaxLength(100);
            e.Property(x => x.ValidationStatus).HasColumnName("validation_status").HasConversion<string>().HasMaxLength(16);
            e.Property(x => x.ValidationMessage).HasColumnName("validation_message").HasMaxLength(1000);
            e.Property(x => x.SourceRowNumber).HasColumnName("source_row_number");
            e.Property(x => x.RowHash).HasColumnName("row_hash").IsRequired().HasMaxLength(64);

            e.HasOne(x => x.ImportPackage)
                .WithMany(p => p.Receipts)
                .HasForeignKey(x => x.ImportPackageId)
                .OnDelete(DeleteBehavior.Cascade)
                .HasConstraintName("fk_receipts_import_packages");

            // Уникальный идентификатор чека — основа выявления повторного импорта.
            e.HasIndex(x => x.CheckUid).IsUnique().HasDatabaseName("ux_receipts_check_uid");
            e.HasIndex(x => x.ImportPackageId).HasDatabaseName("ix_receipts_package_id");
            e.HasIndex(x => x.SettlementDate).HasDatabaseName("ix_receipts_settlement_date");
            e.HasIndex(x => new { x.FiscalDriveNumber, x.FiscalDocumentNumber })
                .HasDatabaseName("ix_receipts_fn_fd");
            e.HasIndex(x => x.TaxpayerInn).HasDatabaseName("ix_receipts_inn");
            e.HasIndex(x => x.RowHash).HasDatabaseName("ix_receipts_row_hash");
        });

        modelBuilder.Entity<SourceRequisite>(e =>
        {
            e.ToTable("source_requisites");
            e.HasKey(x => x.Id);

            e.Property(x => x.Id).HasColumnName("id");
            e.Property(x => x.ReceiptId).HasColumnName("receipt_id");
            e.Property(x => x.OrdinalPosition).HasColumnName("position");
            e.Property(x => x.FieldName).HasColumnName("raw_field_name").IsRequired().HasMaxLength(200);
            e.Property(x => x.FieldValue).HasColumnName("raw_field_value").HasMaxLength(2000);
            e.Property(x => x.DataType).HasColumnName("data_type").IsRequired().HasMaxLength(20);
            e.Property(x => x.SourceFile).HasColumnName("source_file").HasMaxLength(260);
            e.Property(x => x.SourceLine).HasColumnName("source_line");
            e.Property(x => x.IsKey).HasColumnName("is_key");
            e.Property(x => x.Comment).HasColumnName("comment").HasMaxLength(500);

            e.HasOne(x => x.Receipt)
                .WithMany(r => r.Requisites)
                .HasForeignKey(x => x.ReceiptId)
                .OnDelete(DeleteBehavior.Cascade)
                .HasConstraintName("fk_source_requisites_receipts");

            e.HasIndex(x => x.ReceiptId).HasDatabaseName("ix_source_requisites_receipt_id");
            e.HasIndex(x => x.FieldName).HasDatabaseName("ix_source_requisites_raw_field_name");
        });

        modelBuilder.Entity<TaxCheck>(e =>
        {
            e.ToTable("tax_checks");
            e.HasKey(x => x.Id);

            e.Property(x => x.Id).HasColumnName("id");
            e.Property(x => x.ReceiptId).HasColumnName("receipt_id");
            e.Property(x => x.ExpectedSno).HasColumnName("expected_sno").HasMaxLength(100);
            e.Property(x => x.ActualSno).HasColumnName("actual_sno").HasMaxLength(100);
            e.Property(x => x.CalculatedVat).HasColumnName("calculated_vat").HasPrecision(18, 2);
            e.Property(x => x.IsCompliant).HasColumnName("is_compliant");
            e.Property(x => x.ViolationDetails).HasColumnName("violation_details").HasMaxLength(2000);
            e.Property(x => x.CheckedAt).HasColumnName("checked_at");

            e.HasOne(x => x.Receipt)
                .WithMany(r => r.TaxChecks)
                .HasForeignKey(x => x.ReceiptId)
                .OnDelete(DeleteBehavior.Cascade)
                .HasConstraintName("fk_tax_checks_receipts");

            e.HasIndex(x => x.ReceiptId).HasDatabaseName("ix_tax_checks_receipt_id");
        });

        modelBuilder.Entity<AnalyticsReport>(e =>
        {
            e.ToTable("analytics_reports");
            e.HasKey(x => x.Id);

            e.Property(x => x.Id).HasColumnName("id");
            e.Property(x => x.ReportName).HasColumnName("report_name").IsRequired().HasMaxLength(200);
            e.Property(x => x.PeriodFrom).HasColumnName("period_from");
            e.Property(x => x.PeriodTo).HasColumnName("period_to");
            e.Property(x => x.TotalRevenue).HasColumnName("total_revenue").HasPrecision(18, 2);
            e.Property(x => x.TotalVat).HasColumnName("total_vat").HasPrecision(18, 2);
            e.Property(x => x.CreatedAt).HasColumnName("created_at");

            e.HasIndex(x => x.CreatedAt).HasDatabaseName("ix_analytics_reports_created_at");
        });

        modelBuilder.Entity<ReportReceipt>(e =>
        {
            e.ToTable("report_receipts");
            e.HasKey(x => new { x.ReportId, x.ReceiptId });

            e.Property(x => x.ReportId).HasColumnName("report_id");
            e.Property(x => x.ReceiptId).HasColumnName("receipt_id");

            e.HasOne(x => x.Report)
                .WithMany(r => r.ReportReceipts)
                .HasForeignKey(x => x.ReportId)
                .OnDelete(DeleteBehavior.Cascade)
                .HasConstraintName("fk_report_receipts_analytics_reports");

            e.HasOne(x => x.Receipt)
                .WithMany(r => r.ReportReceipts)
                .HasForeignKey(x => x.ReceiptId)
                .OnDelete(DeleteBehavior.Cascade)
                .HasConstraintName("fk_report_receipts_receipts");

            e.HasIndex(x => x.ReceiptId).HasDatabaseName("ix_report_receipts_receipt_id");
        });
    }
}
