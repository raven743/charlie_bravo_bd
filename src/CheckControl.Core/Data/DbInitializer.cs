using System.Data;
using Microsoft.EntityFrameworkCore;

namespace CheckControl.Core.Data;

/// <summary>Создание и обновление схемы локальной базы данных.</summary>
public static class DbInitializer
{
    /// <summary>Создаёт файл БД и таблицы, если их ещё нет, и дополняет схему новыми полями.</summary>
    public static void EnsureSchema(CheckControlDbContext db)
    {
        db.Database.EnsureCreated();
        EnsureRowLogIssueType(db);
    }

    /// <summary>
    /// Добавляет в существующую таблицу RowLogs поле IssueType.
    /// Нужно для баз, созданных предыдущими версиями приложения (EnsureCreated не изменяет таблицы).
    /// </summary>
    private static void EnsureRowLogIssueType(CheckControlDbContext db)
    {
        var connection = db.Database.GetDbConnection();
        var wasClosed = connection.State == ConnectionState.Closed;

        if (wasClosed)
        {
            connection.Open();
        }

        try
        {
            if (!ColumnExists(connection, "RowLogs", "IssueType"))
            {
                using var alter = connection.CreateCommand();
                alter.CommandText = "ALTER TABLE \"RowLogs\" ADD COLUMN \"IssueType\" TEXT NOT NULL DEFAULT 'None';";
                alter.ExecuteNonQuery();
            }

            using var index = connection.CreateCommand();
            index.CommandText =
                "CREATE INDEX IF NOT EXISTS \"IX_RowLogs_IssueType\" ON \"RowLogs\" (\"IssueType\");";
            index.ExecuteNonQuery();
        }
        finally
        {
            if (wasClosed)
            {
                connection.Close();
            }
        }
    }

    private static bool ColumnExists(System.Data.Common.DbConnection connection, string table, string column)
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
}
