namespace CheckControl.Core.Models;

/// <summary>
/// Сохранённый аналитический отчёт за период (ER: ANALYTICS_REPORTS).
/// </summary>
public class AnalyticsReport
{
    public long Id { get; set; }

    public string ReportName { get; set; } = string.Empty;

    public DateTime PeriodFrom { get; set; }

    public DateTime PeriodTo { get; set; }

    public decimal TotalRevenue { get; set; }

    public decimal TotalVat { get; set; }

    public DateTime CreatedAt { get; set; }

    /// <summary>Чеки, вошедшие в отчёт (ER: REPORT_RECEIPTS).</summary>
    public List<ReportReceipt> ReportReceipts { get; set; } = new();
}
