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
    WITH VatPerReceipt AS (
        SELECT
            ReceiptId,
            COALESCE(SUM(CASE WHEN VatRateId NOT IN (1, 2) THEN AmountKopecks ELSE 0 END), 0) AS VatKopecks
        FROM ReceiptVatAmounts
        GROUP BY ReceiptId
    )
    SELECT
        date(r.IssuedAt) AS ReportDate,
        r.SellerName,
        r.CashboxName,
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
                WHEN r.OperationType = 1 THEN COALESCE(v.VatKopecks, 0)
                WHEN r.OperationType = 2 THEN -COALESCE(v.VatKopecks, 0)
                ELSE 0
            END
        ), 0) AS NetVatKopecks
    FROM Receipts r
    JOIN TaxSystems ts ON ts.Code = r.TaxSystemCode
    LEFT JOIN VatPerReceipt v ON v.ReceiptId = r.Id
    GROUP BY date(r.IssuedAt), r.SellerName, r.CashboxName, r.TaxSystemCode, ts.ShortName;
");
    }
}
