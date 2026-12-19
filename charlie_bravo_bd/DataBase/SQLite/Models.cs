using System;
using System.Collections.Generic;

namespace charlie_bravo_bd.DataBase.SQLite;

public class TaxSystem
{
    public int Code { get; set; }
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
    public int FnsTag { get; set; }
    public string Name { get; set; } = null!;

    public ICollection<ReceiptPayment> ReceiptPayments { get; set; } = new List<ReceiptPayment>();
    public ICollection<ControlLimit> ControlLimits { get; set; } = new List<ControlLimit>();
}

public class Receipt
{
    public int Id { get; set; }
    public long FiscalDocNumber { get; set; }
    public int ShiftNumber { get; set; }
    public string KktRegNumber { get; set; } = null!;
    public string FnNumber { get; set; } = null!;
    public string Fpd { get; set; } = null!;
    public string SellerName { get; set; } = null!;
    public string SellerInn { get; set; } = null!;
    public string SettlementAddress { get; set; } = null!;
    public DateTimeOffset IssuedAt { get; set; }
    public int OperationType { get; set; }
    public int TaxSystemCode { get; set; }
    public long TotalAmountKopecks { get; set; }
    public long TotalVatKopecks { get; set; }

    public TaxSystem TaxSystem { get; set; } = null!;
    public ICollection<ReceiptItem> Items { get; set; } = new List<ReceiptItem>();
    public ICollection<ReceiptPayment> Payments { get; set; } = new List<ReceiptPayment>();
}

public class ReceiptItem
{
    public int Id { get; set; }
    public int ReceiptId { get; set; }
    public string Name { get; set; } = null!;
    public long PriceKopecks { get; set; }
    public decimal Quantity { get; set; }
    public int MeasureUnitCode { get; set; }
    public long AmountKopecks { get; set; }
    public int VatRate { get; set; }
    public long VatAmountKopecks { get; set; }

    public Receipt Receipt { get; set; } = null!;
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

public class DailyAnalyticsView
{
    public DateOnly ReportDate { get; set; }
    public int TaxSystemCode { get; set; }
    public string TaxSystemName { get; set; } = null!;
    public int IncomeReceiptsCount { get; set; }
    public int ReturnReceiptsCount { get; set; }
    public long GrossIncomeKopecks { get; set; }
    public long IncomeReturnKopecks { get; set; }
    public long NetRevenueKopecks { get; set; }
    public long NetVatKopecks { get; set; }
}
