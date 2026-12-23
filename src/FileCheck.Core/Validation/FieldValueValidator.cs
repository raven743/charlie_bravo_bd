using System.Globalization;
using System.Text.RegularExpressions;
using FileCheck.Core.Models;

namespace FileCheck.Core.Validation;

/// <summary>
/// Проверка значения поля по правилу: обязательность, длина, тип (целое, decimal, дата,
/// ИНН, ФПД, ФН, ККТ), числовой диапазон и регулярное выражение. На одно поле выдаётся
/// не более одного замечания — первого по порядку проверок.
/// </summary>
internal static class FieldValueValidator
{
    private static readonly TimeSpan RegexTimeout = TimeSpan.FromSeconds(1);

    public static void Validate(
        string? rawValue,
        ValidationRule rule,
        int recordNumber,
        int? lineNumber,
        IssueCollector issues)
    {
        var value = (rawValue ?? string.Empty).Trim();
        var fieldName = rule.FieldLabel;

        if (value.Length == 0)
        {
            if (rule.IsRequired)
            {
                issues.Error(IssueScope.Record, "FIELD_EMPTY", $"Не заполнено обязательное поле «{fieldName}».", recordNumber, lineNumber, fieldName);
            }

            return;
        }

        var minLength = rule.MinLength ?? 0;
        var maxLength = rule.MaxLength ?? 0;
        if ((minLength > 0 && value.Length < minLength) || (maxLength > 0 && value.Length > maxLength))
        {
            issues.Error(
                IssueScope.Record,
                "FIELD_LENGTH",
                $"Поле «{fieldName}»: длина значения {value.Length} не соответствует ограничению ({LengthLimitText(rule)}).",
                recordNumber,
                lineNumber,
                fieldName,
                value);
            return;
        }

        decimal numericValue = 0m;
        var hasNumeric = false;

        switch (rule.DataType)
        {
            case FieldDataType.String:
                break;

            case FieldDataType.Integer:
                if (!long.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var longValue))
                {
                    TypeError(issues, rule, fieldName, value, recordNumber, lineNumber);
                    return;
                }

                numericValue = longValue;
                hasNumeric = true;
                break;

            case FieldDataType.Decimal:
                if (!ValueParsers.TryParseMoney(value, out numericValue))
                {
                    TypeError(issues, rule, fieldName, value, recordNumber, lineNumber);
                    return;
                }

                hasNumeric = true;
                break;

            case FieldDataType.Date:
                if (!ValueParsers.TryParseDate(value, out _))
                {
                    TypeError(issues, rule, fieldName, value, recordNumber, lineNumber);
                    return;
                }

                break;

            case FieldDataType.Inn:
                if (!IsAsciiDigits(value, 10, 12) || (value.Length != 10 && value.Length != 12))
                {
                    TypeError(issues, rule, fieldName, value, recordNumber, lineNumber);
                    return;
                }

                break;

            case FieldDataType.Fpd:
                // В выгрузках ОФД ФП может быть числом без ведущих нулей (до 10 цифр).
                if (!IsAsciiDigits(value, 1, 10))
                {
                    TypeError(issues, rule, fieldName, value, recordNumber, lineNumber);
                    return;
                }

                break;

            case FieldDataType.Fn:
                if (!IsAsciiDigits(value, 10, 16))
                {
                    TypeError(issues, rule, fieldName, value, recordNumber, lineNumber);
                    return;
                }

                break;

            case FieldDataType.Kkt:
                if (!IsAsciiDigits(value, 14, 16))
                {
                    TypeError(issues, rule, fieldName, value, recordNumber, lineNumber);
                    return;
                }

                break;
        }

        if (hasNumeric && (rule.MinValue is decimal || rule.MaxValue is decimal))
        {
            var belowMin = rule.MinValue is decimal min && numericValue < min;
            var aboveMax = rule.MaxValue is decimal max && numericValue > max;
            if (belowMin || aboveMax)
            {
                issues.Error(
                    IssueScope.Record,
                    "FIELD_RANGE",
                    $"Поле «{fieldName}»: значение {value} вне допустимого диапазона ({RangeText(rule.MinValue, rule.MaxValue)}).",
                    recordNumber,
                    lineNumber,
                    fieldName,
                    value);
                return;
            }
        }

        if (!string.IsNullOrWhiteSpace(rule.Pattern))
        {
            try
            {
                if (!Regex.IsMatch(value, rule.Pattern, RegexOptions.CultureInvariant, RegexTimeout))
                {
                    issues.Error(
                        IssueScope.Record,
                        "FIELD_PATTERN",
                        $"Поле «{fieldName}»: значение «{Shorten(value, 120)}» не соответствует шаблону {rule.Pattern}.",
                        recordNumber,
                        lineNumber,
                        fieldName,
                        value);
                }
            }
            catch (ArgumentException)
            {
                issues.Error(
                    IssueScope.Record,
                    "FIELD_PATTERN_INVALID",
                    $"Поле «{fieldName}»: правило содержит некорректный шаблон регулярного выражения {rule.Pattern}.",
                    recordNumber,
                    lineNumber,
                    fieldName,
                    value);
            }
            catch (RegexMatchTimeoutException)
            {
                issues.Error(
                    IssueScope.Record,
                    "FIELD_PATTERN_TIMEOUT",
                    $"Поле «{fieldName}»: проверка по шаблону заняла слишком много времени.",
                    recordNumber,
                    lineNumber,
                    fieldName,
                    value);
            }
        }
    }

    private static void TypeError(
        IssueCollector issues,
        ValidationRule rule,
        string fieldName,
        string value,
        int recordNumber,
        int? lineNumber)
    {
        issues.Error(
            IssueScope.Record,
            "FIELD_TYPE",
            $"Поле «{fieldName}»: значение «{Shorten(value, 120)}» не соответствует типу «{rule.DataTypeText}».",
            recordNumber,
            lineNumber,
            fieldName,
            value);
    }

    private static bool IsAsciiDigits(string value, int minLength, int maxLength)
    {
        if (value.Length < minLength || value.Length > maxLength)
        {
            return false;
        }

        foreach (var ch in value)
        {
            if (ch is < '0' or > '9')
            {
                return false;
            }
        }

        return true;
    }

    private static string LengthLimitText(ValidationRule rule)
    {
        if (rule.MinLength is int min && rule.MaxLength is int max)
        {
            return $"{min}–{max} символов";
        }

        if (rule.MinLength is int minOnly)
        {
            return $"не менее {minOnly} символов";
        }

        return rule.MaxLength is int maxOnly ? $"не более {maxOnly} символов" : string.Empty;
    }

    private static string RangeText(decimal? min, decimal? max)
    {
        static string Number(decimal value) => value.ToString("0.####", DisplayText.Culture);

        if (min is decimal minValue && max is decimal maxValue)
        {
            return $"от {Number(minValue)} до {Number(maxValue)}";
        }

        if (min is decimal minOnly)
        {
            return $"не меньше {Number(minOnly)}";
        }

        return max is decimal maxOnly ? $"не больше {Number(maxOnly)}" : string.Empty;
    }

    private static string Shorten(string value, int maxLength)
    {
        return value.Length <= maxLength ? value : value[..maxLength] + "…";
    }
}
