namespace CheckControl.Core.Models;

/// <summary>
/// Результат проверки чека по СНО и НДС (ER: TAX_CHECKS, модуль Golf).
/// </summary>
public class TaxCheck
{
    public long Id { get; set; }

    public long ReceiptId { get; set; }

    public Receipt? Receipt { get; set; }

    /// <summary>Ожидаемая система налогообложения.</summary>
    public string? ExpectedSno { get; set; }

    /// <summary>Фактическая СНО из чека.</summary>
    public string? ActualSno { get; set; }

    /// <summary>Расчётная сумма НДС.</summary>
    public decimal? CalculatedVat { get; set; }

    /// <summary>Признак соответствия чека ожидаемым параметрам.</summary>
    public bool IsCompliant { get; set; }

    /// <summary>Описание выявленных нарушений.</summary>
    public string? ViolationDetails { get; set; }

    public DateTime CheckedAt { get; set; }
}
