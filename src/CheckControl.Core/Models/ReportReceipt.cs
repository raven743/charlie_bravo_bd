namespace CheckControl.Core.Models;

/// <summary>
/// Связь отчёта и чека (ER: REPORT_RECEIPTS, составной первичный ключ).
/// </summary>
public class ReportReceipt
{
    public long ReportId { get; set; }

    public AnalyticsReport? Report { get; set; }

    public long ReceiptId { get; set; }

    public Receipt? Receipt { get; set; }
}
