using charlie_bravo_bd.DataBase.SQLite;
using Microsoft.EntityFrameworkCore;
using System;
using System.IO;
using System.Windows;

namespace charlie_bravo_bd;

public partial class App : Application
{
    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        try
        {
            InitializeDatabase();
        }
        catch (Exception ex)
        {
            MessageBox.Show(
                $"Ошибка при инициализации локальной базы данных:\n{ex.Message}",
                "Критическая ошибка БД",
                MessageBoxButton.OK,
                MessageBoxImage.Error);
            Shutdown();
        }
    }

    private static void InitializeDatabase()
    {
        using var db = new AppDbContext();

        db.Database.EnsureCreated();

        db.Database.ExecuteSqlRaw(@"
            CREATE VIEW IF NOT EXISTS vw_DailyAnalytics AS
            SELECT
                date(r.IssuedAt) AS ReportDate,
                r.TaxSystemCode,
                ts.ShortName AS TaxSystemName,
                COUNT(CASE WHEN r.OperationType = 1 THEN 1 END) AS IncomeReceiptsCount,
                COUNT(CASE WHEN r.OperationType = 2 THEN 1 END) AS ReturnReceiptsCount,
                COALESCE(SUM(CASE WHEN r.OperationType = 1 THEN r.TotalAmountKopecks ELSE 0 END), 0) AS GrossIncomeKopecks,
                COALESCE(SUM(CASE WHEN r.OperationType = 2 THEN r.TotalAmountKopecks ELSE 0 END), 0) AS IncomeReturnKopecks,
                COALESCE(SUM(
                    CASE
                        WHEN r.OperationType = 1 THEN r.TotalAmountKopecks
                        WHEN r.OperationType = 2 THEN -r.TotalAmountKopecks
                        ELSE 0
                    END
                ), 0) AS NetRevenueKopecks,
                COALESCE(SUM(
                    CASE
                        WHEN r.OperationType = 1 THEN r.TotalVatKopecks
                        WHEN r.OperationType = 2 THEN -r.TotalVatKopecks
                        ELSE 0
                    END
                ), 0) AS NetVatKopecks
            FROM Receipts r
            JOIN TaxSystems ts ON ts.Code = r.TaxSystemCode
            GROUP BY date(r.IssuedAt), r.TaxSystemCode, ts.ShortName;
        ");
    }
}
