namespace FileCheck.Core.Models;

/// <summary>Формат проверяемого файла.</summary>
public enum FileFormat
{
    /// <summary>Текстовый файл с разделителями (CSV/TXT).</summary>
    Csv,

    /// <summary>Документ XML.</summary>
    Xml,

    /// <summary>Книга Excel (XLSX).</summary>
    Xlsx
}

/// <summary>Тип значения поля для правил проверки.</summary>
public enum FieldDataType
{
    /// <summary>Произвольная строка.</summary>
    String,

    /// <summary>Целое число.</summary>
    Integer,

    /// <summary>Десятичное число (в т. ч. денежные суммы).</summary>
    Decimal,

    /// <summary>Дата / дата-время.</summary>
    Date,

    /// <summary>ИНН: ровно 10 или 12 цифр.</summary>
    Inn,

    /// <summary>Фискальный признак документа (ФПД): ровно 10 цифр.</summary>
    Fpd,

    /// <summary>Номер фискального накопителя (ФН): 10–16 цифр.</summary>
    Fn,

    /// <summary>Регистрационный номер ККТ: 14–16 цифр.</summary>
    Kkt
}

/// <summary>Важность замечания.</summary>
public enum IssueSeverity
{
    /// <summary>Ошибка: проверка не пройдена.</summary>
    Error,

    /// <summary>Предупреждение: проверка пройдена с замечаниями.</summary>
    Warning
}

/// <summary>Область, к которой относится замечание.</summary>
public enum IssueScope
{
    /// <summary>Структура файла целиком (пустой файл, некорректный XML, нет записей и т. п.).</summary>
    Structure,

    /// <summary>Заголовок CSV / схема полей XML (отсутствие обязательного поля, дубли колонок).</summary>
    Header,

    /// <summary>Конкретная запись (строка CSV или элемент записи XML).</summary>
    Record
}

/// <summary>Итоговый статус проверки файла.</summary>
public enum RunStatus
{
    /// <summary>Проверка пройдена, замечаний нет.</summary>
    Passed,

    /// <summary>Проверка пройдена, есть только предупреждения.</summary>
    PassedWithWarnings,

    /// <summary>Проверка не пройдена: есть ошибки или нарушена структура файла.</summary>
    Failed
}
