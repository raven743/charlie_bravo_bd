using System.Data;
using System.Data.Common;
using Microsoft.EntityFrameworkCore;

namespace CheckControl.Core.Data;

/// <summary>
/// Создание и обновление схемы локальной базы данных.
/// Схема приводится к единой ER-диаграмме v2 (snake_case-таблицы и связи).
/// </summary>
public static class DbInitializer
{
    /// <summary>
    /// Создаёт схему для новой БД, обновляет существующую БД предыдущей версии
    /// и добавляет недостающие поля расширения импорта.
    /// </summary>
    public static void EnsureSchema(CheckControlDbContext db)
    {
        var connection = db.Database.GetDbConnection();
        var wasClosed = connection.State == ConnectionState.Closed;

        if (wasClosed)
        {
            connection.Open();
        }

        try
        {
            if (IsLegacySchema(connection))
            {
                MigrateLegacySchema(db, connection);
            }
            else
            {
                db.Database.EnsureCreated();
            }

            EnsureRowLogIssueType(connection);
        }
        finally
        {
            if (wasClosed)
            {
                connection.Close();
            }
        }
    }

    /// <summary>
    /// Старая схема (PascalCase-таблицы ImportPackages/Receipts/...),
    /// созданная предыдущими версиями приложения.
    /// </summary>
    private static bool IsLegacySchema(DbConnection connection)
    {
        return TableExists(connection, "ImportPackages") && !TableExists(connection, "import_packages");
    }

    /// <summary>
    /// Переносит данные из старой схемы в новую ER v2, сохраняя пакеты, чеки,
    /// исходные реквизиты и журнал строк.
    /// </summary>
    private static void MigrateLegacySchema(CheckControlDbContext db, DbConnection connection)
    {
        Execute(connection, "PRAGMA foreign_keys=OFF;");

        if (TableExists(connection, "RowLogs") && !ColumnExists(connection, "RowLogs", "IssueType"))
        {
            Execute(connection, "ALTER TABLE \"RowLogs\" ADD COLUMN \"IssueType\" TEXT NOT NULL DEFAULT 'None';");
        }

        RenameTable(connection, "SourceRequisites", "_legacy_source_requisites");
        RenameTable(connection, "RowLogs", "_legacy_row_logs");
        RenameTable(connection, "Receipts", "_legacy_receipts");
        RenameTable(connection, "ImportPackages", "_legacy_import_packages");

        // Создаём новую схему по текущей EF-модели.
        Execute(connection, db.Database.GenerateCreateScript());

        Execute(connection, """
            INSERT INTO import_packages
                (id, file_name, format, file_hash, imported_at, status, total_rows, success_rows, error_rows,
                 file_size_bytes, source_name, period_from, period_to, imported_rows, rejected_rows,
                 warning_rows, duplicate_rows, error_message, comment)
            SELECT
                Id, FileName,
                CASE Format
                    WHEN 'Csv' THEN 'CSV'
                    WHEN 'Xml' THEN 'XML'
                    WHEN 'Xlsx' THEN 'XLSX'
                    ELSE Format
                END,
                FileHash, ImportedAt, Status, TotalRecords, SuccessRecords, ErrorRecords,
                FileSizeBytes, SourceName, PeriodFrom, PeriodTo, ImportedRecords, RejectedRecords,
                WarningRecords, DuplicateRecords, ErrorMessage, Comment
            FROM _legacy_import_packages;
            """);

        Execute(connection, """
            INSERT INTO import_logs (package_id, event_time, level, stage, operator_user, summary)
            SELECT
                Id, ImportedAt,
                CASE
                    WHEN ErrorRecords > 0 THEN 'Error'
                    WHEN WarningRecords > 0 OR DuplicateRecords > 0 THEN 'Warning'
                    ELSE 'Info'
                END,
                'Save', 'local', 'Импорт файла ' || FileName
            FROM _legacy_import_packages;
            """);

        Execute(connection, """
            INSERT INTO receipts
                (id, package_id, check_uid, fd_number, fpd_sign, fn_number, kkt_reg_number, inn,
                 taxpayer_name, settlement_date, operation_type, total_sum, cash_sum, electronic_sum,
                 vat_sum, taxation_system, validation_status, validation_message, source_row_number, row_hash)
            SELECT
                Id, ImportPackageId, CheckUid, FiscalDocumentNumber, FiscalSign, FiscalDriveNumber,
                RegistrationNumber, TaxpayerInn, TaxpayerName, SettlementDate,
                CASE OperationType
                    WHEN 'Income' THEN 'Приход'
                    WHEN 'IncomeRefund' THEN 'Возврат прихода'
                    WHEN 'Expense' THEN 'Расход'
                    WHEN 'ExpenseRefund' THEN 'Возврат расхода'
                    ELSE OperationType
                END,
                TotalSum, CashSum, ElectronicSum, VatSum, TaxationSystem, ValidationStatus,
                ValidationMessage, SourceRowNumber, RowHash
            FROM _legacy_receipts;
            """);

        Execute(connection, """
            INSERT INTO source_requisites
                (id, receipt_id, position, raw_field_name, raw_field_value, data_type,
                 source_file, source_line, is_key, comment)
            SELECT
                Id, ReceiptId, OrdinalPosition, FieldName, FieldValue, DataType,
                SourceFile, SourceLine, IsKey, Comment
            FROM _legacy_source_requisites;
            """);

        Execute(connection, """
            INSERT INTO row_logs
                (id, import_log_id, package_id, line_number, raw_snippet, status, issue_type,
                 message, check_uid, source_file)
            SELECT
                rl.Id, il.Id, rl.ImportPackageId, rl.SourceLine, NULL,
                CASE rl.Status
                    WHEN 'Success' THEN 'OK'
                    WHEN 'OK' THEN 'OK'
                    WHEN 'Warning' THEN 'Warning'
                    WHEN 'Error' THEN 'Error'
                    ELSE rl.Status
                END,
                rl.IssueType, rl.Message, rl.CheckUid, rl.SourceFile
            FROM _legacy_row_logs rl
            JOIN import_logs il ON il.package_id = rl.ImportPackageId;
            """);

        Execute(connection, "DROP TABLE IF EXISTS \"_legacy_source_requisites\";");
        Execute(connection, "DROP TABLE IF EXISTS \"_legacy_row_logs\";");
        Execute(connection, "DROP TABLE IF EXISTS \"_legacy_receipts\";");
        Execute(connection, "DROP TABLE IF EXISTS \"_legacy_import_packages\";");

        Execute(connection, "PRAGMA foreign_keys=ON;");
    }

    /// <summary>
    /// Добавляет поле issue_type в row_logs для БД, созданных промежуточными версиями.
    /// </summary>
    private static void EnsureRowLogIssueType(DbConnection connection)
    {
        if (!TableExists(connection, "row_logs"))
        {
            return;
        }

        if (!ColumnExists(connection, "row_logs", "issue_type"))
        {
            Execute(connection, "ALTER TABLE \"row_logs\" ADD COLUMN \"issue_type\" TEXT NOT NULL DEFAULT 'None';");
        }

        Execute(connection, "CREATE INDEX IF NOT EXISTS \"ix_row_logs_issue_type\" ON \"row_logs\" (\"issue_type\");");
    }

    private static void RenameTable(DbConnection connection, string oldName, string newName)
    {
        if (TableExists(connection, oldName))
        {
            Execute(connection, $"ALTER TABLE \"{oldName}\" RENAME TO \"{newName}\";");
        }
    }

    private static bool TableExists(DbConnection connection, string table)
    {
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT 1 FROM sqlite_master WHERE type = 'table' AND name = $name LIMIT 1;";

        var parameter = command.CreateParameter();
        parameter.ParameterName = "$name";
        parameter.Value = table;
        command.Parameters.Add(parameter);

        return command.ExecuteScalar() is not null;
    }

    private static bool ColumnExists(DbConnection connection, string table, string column)
    {
        using var command = connection.CreateCommand();
        command.CommandText = $"PRAGMA table_info(\"{table}\");";

        using var reader = command.ExecuteReader();
        while (reader.Read())
        {
            // Имя столбца в PRAGMA table_info — вторая колонка (индекс 1).
            if (string.Equals(reader.GetString(1), column, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }

    private static void Execute(DbConnection connection, string sql)
    {
        using var command = connection.CreateCommand();
        command.CommandText = sql;
        command.ExecuteNonQuery();
    }
}
