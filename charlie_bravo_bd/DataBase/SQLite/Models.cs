using System;
using System.Collections.Generic;

namespace charlie_bravo_bd.DataBase.SQLite;

public class TaxSystem
{
    public int Code { get; set; }
    public string CsvName { get; set; } = null!;
    public string ShortName { get; set; } = null!;
    public string FullName { get; set; } = null!;

    public ICollection<Receipt> Receipts { get; set; } = new List<Receipt>();
    public ICollection<ControlLimit> ControlLimits { get; set; } = new List<ControlLimit>();
    public ICollection<SavedReport> SavedReports { get; set; } = new List<SavedReport>();
}

public class PaymentType
{
    public int Id { get; set; }
    public string Code { get; set; } = null!;
    public string CsvColumnName { get; set; } = null!;
    public string Name { get; set; } = null!;

    public ICollection<ReceiptPayment> ReceiptPayments { get; set; } = new List<ReceiptPayment>();
    public ICollection<ControlLimit> ControlLimits { get; set; } = new List<ControlLimit>();
}

public class VatRate
{
    public int Id { get; set; }
    public string Code { get; set; } = null!;
    public string CsvColumnName { get; set; } = null!;
    public string Name { get; set; } = null!;

    public ICollection<ReceiptVatAmount> ReceiptVatAmounts { get; set; } = new List<ReceiptVatAmount>();
}

public class Receipt
{
    public int Id { get; set; }

    // Фискальные реквизиты
    public long FiscalDocNumber { get; set; }
    public string FiscalDocType { get; set; } = null!;
    public int ShiftNumber { get; set; }
    public int ReceiptNumberInShift { get; set; }
    public string KktRegNumber { get; set; } = null!;
    public string FnNumber { get; set; } = null!;
    public string Fpd { get; set; } = null!;

    // Точка продаж и кассир
    public string SellerName { get; set; } = null!;
    public string? SellerInn { get; set; }
    public string CashboxName { get; set; } = null!;
    public string? CashboxComment { get; set; }
    public string SettlementAddress { get; set; } = null!;
    public string? CashierName { get; set; }
    public string? CashierInn { get; set; }

    // Дата, тип и способ расчёта
    public DateTimeOffset IssuedAt { get; set; }
    public int OperationType { get; set; }
    public string? CalculationMethod { get; set; }
    public string? SubjectIdTag1191 { get; set; }
    public int TaxSystemCode { get; set; }

    // Покупатель и статус
    public string? CustomerInn { get; set; }
    public string? CustomerName { get; set; }
    public string FnsStatus { get; set; } = null!;

    // Итог чека в копейках
    public long TotalAmountKopecks { get; set; }

    public TaxSystem TaxSystem { get; set; } = null!;
    public ICollection<ReceiptPayment> Payments { get; set; } = new List<ReceiptPayment>();
    public ICollection<ReceiptVatAmount> VatAmounts { get; set; } = new List<ReceiptVatAmount>();
}

public class ReceiptPayment
{
    public int Id { get; set; }
    public int ReceiptId { get; set; }
    public int PaymentTypeId { get; set; }
    public long AmountKopecks { get; set; }

    public Receipt Receipt { get; set; } = null!;
    public PaymentType PaymentType { get; set; } = null!;
}

public class ReceiptVatAmount
{
    public int Id { get; set; }
    public int ReceiptId { get; set; }
    public int VatRateId { get; set; }
    public long AmountKopecks { get; set; }

    public Receipt Receipt { get; set; } = null!;
    public VatRate VatRate { get; set; } = null!;
}

public class LimitParameterType
{
    public int Id { get; set; }
    public string Code { get; set; } = null!;
    public string Name { get; set; } = null!;
    public string UnitType { get; set; } = null!; // "KOPECKS", "PERCENT", "COUNT"
    public string? Description { get; set; }

    public ICollection<ControlLimit> ControlLimits { get; set; } = new List<ControlLimit>();
}

public class ControlLimit
{
    public int Id { get; set; }
    public int ParameterTypeId { get; set; }
    public string? SellerInn { get; set; }
    public int? TaxSystemCode { get; set; }
    public int? PaymentTypeId { get; set; }
    public long? AmountKopecks { get; set; }
    public decimal? DecimalValue { get; set; }
    public DateTimeOffset ValidFrom { get; set; }
    public DateTimeOffset? ValidTo { get; set; }
    public bool IsActive { get; set; } = true;
    public string? Comment { get; set; }
    public DateTimeOffset CreatedAt { get; set; }

    public LimitParameterType ParameterType { get; set; } = null!;
    public TaxSystem? TaxSystem { get; set; }
    public PaymentType? PaymentType { get; set; }
}

public class SavedReport
{
    public int Id { get; set; }
    public string Title { get; set; } = null!;
    public DateOnly PeriodStart { get; set; }
    public DateOnly PeriodEnd { get; set; }
    public string? SellerName { get; set; }
    public int? TaxSystemCode { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public long TotalIncomeKopecks { get; set; }
    public long TotalReturnKopecks { get; set; }
    public long NetRevenueKopecks { get; set; }
    public long TotalVatKopecks { get; set; }
    public int ReceiptsCount { get; set; }
    public bool LimitExceeded { get; set; }
    public string? Notes { get; set; }

    public TaxSystem? TaxSystem { get; set; }
}

// Keyless-сущность для чтения из представления vw_DailyAnalytics
public class DailyAnalyticsView
{
    public DateOnly ReportDate { get; set; }
    public string SellerName { get; set; } = null!;
    public string CashboxName { get; set; } = null!;
    public int TaxSystemCode { get; set; }
    public string TaxSystemName { get; set; } = null!;
    public int IncomeReceiptsCount { get; set; }
    public int ReturnReceiptsCount { get; set; }
    public long GrossIncomeKopecks { get; set; }
    public long IncomeReturnKopecks { get; set; }
    public long NetRevenueKopecks { get; set; }
    public long NetVatKopecks { get; set; }
}
