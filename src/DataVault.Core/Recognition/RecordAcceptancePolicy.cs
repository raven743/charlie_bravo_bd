namespace DataVault.Core.Recognition;

/// <summary>
/// Политика приёма распознанных записей. Определяет, какая запись считается
/// корректно распознанной и подлежит сохранению в локальную БД.
/// </summary>
public sealed class RecordAcceptancePolicy
{
    /// <summary>Минимальная уверенность распознавания (0–1). По умолчанию 0,80.</summary>
    public double MinimumConfidence { get; set; } = 0.80;

    /// <summary>
    /// Отклонять записи с уверенностью ниже <see cref="MinimumConfidence"/>.
    /// Если <c>false</c>, такие записи сохраняются с предупреждением.
    /// </summary>
    public bool RejectLowConfidence { get; set; } = true;

    /// <summary>Требовать ИНН пользователя.</summary>
    public bool RequireInn { get; set; } = true;

    /// <summary>Требовать регистрационный номер ККТ.</summary>
    public bool RequireKkt { get; set; } = true;

    /// <summary>Требовать наименование покупателя.</summary>
    public bool RequireBuyerName { get; set; }

    /// <summary>Минимальная допустимая итоговая сумма.</summary>
    public decimal MinimumTotal { get; set; } = 0.01m;

    /// <summary>Максимальная допустимая итоговая сумма.</summary>
    public decimal MaximumTotal { get; set; } = 999_999_999_999m;

    /// <summary>Максимальная длина сохраняемого исходного фрагмента.</summary>
    public int MaxRawPayloadLength { get; set; } = 4000;

    /// <summary>Максимальная длина JSON дополнительных полей.</summary>
    public int MaxExtraJsonLength { get; set; } = 8000;

    /// <summary>Политика по умолчанию для продукта.</summary>
    public static RecordAcceptancePolicy Default { get; } = new();

    /// <summary>Копия политики с другим значением <see cref="RequireInn"/>.</summary>
    public RecordAcceptancePolicy WithRequireInn(bool requireInn)
    {
        return new RecordAcceptancePolicy
        {
            MinimumConfidence = MinimumConfidence,
            RejectLowConfidence = RejectLowConfidence,
            RequireInn = requireInn,
            RequireKkt = RequireKkt,
            RequireBuyerName = RequireBuyerName,
            MinimumTotal = MinimumTotal,
            MaximumTotal = MaximumTotal,
            MaxRawPayloadLength = MaxRawPayloadLength,
            MaxExtraJsonLength = MaxExtraJsonLength
        };
    }
}
