using System.Security.Cryptography;
using FileCheck.Core.Models;

namespace FileCheck.Core.Validation;

/// <summary>
/// Проверка файла по профилю: структура CSV/XML, обязательные поля и форматы значений.
/// Не обращается к БД и не зависит от WPF — может использоваться службами CheckControl напрямую.
/// </summary>
public static class FileValidator
{
    /// <summary>Максимальный размер проверяемого файла (100 МБ).</summary>
    public const long MaxFileSizeBytes = 100L * 1024 * 1024;

    /// <summary>
    /// Проверяет файл и возвращает несохранённый результат (<see cref="ValidationRun"/>).
    /// Исключения: файл не найден, превышен размер, формат файла не соответствует профилю.
    /// </summary>
    public static ValidationRun Validate(string path, ValidationProfile profile)
    {
        ArgumentNullException.ThrowIfNull(profile);
        if (string.IsNullOrWhiteSpace(path))
        {
            throw new ArgumentException("Не задан путь к файлу.", nameof(path));
        }

        var fileInfo = new FileInfo(path);
        if (!fileInfo.Exists)
        {
            throw new FileNotFoundException("Файл не найден.", path);
        }

        if (fileInfo.Length > MaxFileSizeBytes)
        {
            throw new InvalidOperationException(
                $"Размер файла превышает {MaxFileSizeBytes / (1024 * 1024)} МБ.");
        }

        var format = FileFormatDetector.Detect(path);
        if (format != profile.Format)
        {
            throw new InvalidOperationException(
                $"Профиль «{profile.Name}» предназначен для {DisplayText.Format(profile.Format)}, " +
                $"а файл «{fileInfo.Name}» — {DisplayText.Format(format)}. " +
                $"Выберите профиль для {DisplayText.Format(format)}.");
        }

        var bytes = File.ReadAllBytes(path);

        var run = new ValidationRun
        {
            FileName = fileInfo.Name,
            FilePath = fileInfo.FullName,
            Format = format,
            FileSizeBytes = fileInfo.Length,
            FileHash = Convert.ToHexString(SHA256.HashData(bytes)),
            CheckedAt = DateTime.Now,
            ProfileId = profile.Id > 0 ? profile.Id : null,
            ProfileName = profile.Name,
            RuleCount = profile.Rules.Count(r => r.IsEnabled),
            StructureValid = true,
            Status = RunStatus.Failed
        };

        var issues = new IssueCollector();

        if (bytes.Length == 0)
        {
            run.StructureValid = false;
            run.StructureSummary = "Кодировка: — · файл пуст";
            issues.Error(IssueScope.Structure, "FILE_EMPTY", "Файл пуст.");
            Finish(run, issues);
            return run;
        }

        if (format == FileFormat.Csv)
        {
            ValidateCsv(bytes, profile, run, issues);
        }
        else if (format == FileFormat.Xlsx)
        {
            ValidateXlsx(bytes, profile, run, issues);
        }
        else
        {
            ValidateXml(bytes, profile, run, issues);
        }

        Finish(run, issues);
        return run;
    }

    private static void ValidateCsv(byte[] bytes, ValidationProfile profile, ValidationRun run, IssueCollector issues)
    {
        var (text, encodingName, _) = TextFileDecoder.Decode(bytes);
        if (text.Contains('\0'))
        {
            AddBinaryError(encodingName, run, issues);
            return;
        }

        var parse = CsvFileReader.Parse(text);
        var delimiterText = DescribeDelimiter(parse.Delimiter);
        var structurePrefix = $"Кодировка: {encodingName} · разделитель «{delimiterText}»";

        if (!parse.Success)
        {
            run.StructureValid = false;
            run.StructureSummary = structurePrefix + " · структура не распознана";
            issues.Error(
                IssueScope.Structure,
                "CSV_INVALID",
                parse.ErrorMessage ?? "Некорректный CSV.",
                lineNumber: parse.ErrorLine > 0 ? parse.ErrorLine : null);
            return;
        }

        ValidateTableRows(parse.Rows, profile, run, issues, structurePrefix, "CSV");
    }

    private static void ValidateXlsx(byte[] bytes, ValidationProfile profile, ValidationRun run, IssueCollector issues)
    {
        var parse = XlsxFileReader.Parse(bytes);
        if (!parse.Success)
        {
            run.StructureValid = false;
            run.StructureSummary = "XLSX · структура не распознана";
            issues.Error(
                IssueScope.Structure,
                "XLSX_INVALID",
                parse.ErrorMessage ?? "Не удалось прочитать XLSX.");
            return;
        }

        var sheetText = string.IsNullOrWhiteSpace(parse.SheetName) ? "первый лист" : $"лист «{parse.SheetName}»";
        ValidateTableRows(parse.Rows, profile, run, issues, $"XLSX · {sheetText}", "XLSX");
    }

    /// <summary>Общая проверка табличных данных (CSV и XLSX): заголовки, обязательные поля, записи.</summary>
    private static void ValidateTableRows(
        List<CsvRawRow> rows,
        ValidationProfile profile,
        ValidationRun run,
        IssueCollector issues,
        string structurePrefix,
        string errorCodePrefix)
    {
        if (rows.Count == 0)
        {
            run.StructureValid = false;
            run.StructureSummary = structurePrefix + " · заголовок не найден";
            issues.Error(IssueScope.Structure, errorCodePrefix + "_HEADER_MISSING", "Не найдена строка заголовков файла.");
            return;
        }

        var headerRow = rows[0];
        var headerLine = headerRow.LineNumber;
        var header = headerRow.Values
            .Select(v => v.Trim().TrimStart('\uFEFF').Trim())
            .ToList();

        if (header.All(string.IsNullOrWhiteSpace))
        {
            run.StructureValid = false;
            run.StructureSummary = structurePrefix + " · заголовок не найден";
            issues.Error(IssueScope.Structure, errorCodePrefix + "_HEADER_MISSING", "Не найдена строка заголовков файла.", lineNumber: headerLine);
            return;
        }

        // Пустые и повторяющиеся колонки — предупреждения структуры заголовка.
        var seenColumns = new Dictionary<string, int>(StringComparer.Ordinal);
        for (var i = 0; i < header.Count; i++)
        {
            var name = header[i];
            if (string.IsNullOrWhiteSpace(name))
            {
                issues.Warning(
                    IssueScope.Header,
                    "HEADER_EMPTY_COLUMN",
                    $"Колонка №{i + 1} не имеет имени и не участвует в проверке.",
                    lineNumber: headerLine,
                    fieldName: $"Колонка {i + 1}");
                continue;
            }

            var key = NameNormalizer.NormalizeName(name);
            if (key.Length == 0)
            {
                continue;
            }

            if (seenColumns.TryGetValue(key, out var firstIndex))
            {
                issues.Warning(
                    IssueScope.Header,
                    "HEADER_DUPLICATE",
                    $"Колонка «{name}» повторяется (позиции {firstIndex + 1} и {i + 1}); используется первая.",
                    lineNumber: headerLine,
                    fieldName: name);
            }
            else
            {
                seenColumns[key] = i;
            }
        }

        var activeRules = profile.Rules
            .Where(r => r.IsEnabled)
            .OrderBy(r => r.SortOrder)
            .ThenBy(r => r.Id)
            .ToList();

        var matchedColumns = new List<(ValidationRule Rule, int Column)>();
        foreach (var rule in activeRules)
        {
            var matcher = new FieldMatcher(rule);
            var column = -1;

            for (var i = 0; i < header.Count; i++)
            {
                if (string.IsNullOrWhiteSpace(header[i]))
                {
                    continue;
                }

                if (matcher.MatchesHeader(header[i]))
                {
                    column = i;
                    break;
                }
            }

            if (column >= 0)
            {
                matchedColumns.Add((rule, column));
            }
            else if (rule.IsRequired)
            {
                issues.Error(
                    IssueScope.Header,
                    "HEADER_REQUIRED_MISSING",
                    $"В заголовке файла отсутствует обязательное поле «{rule.FieldLabel}» " +
                    $"(колонка «{rule.FieldName}» или её синонимы).",
                    lineNumber: headerLine,
                    fieldName: rule.FieldLabel);
            }
        }

        var recordNumber = 0;
        foreach (var row in rows.Skip(1))
        {
            // Итоговая строка выгрузки ОФД («Итого:; ...») не является записью.
            if (row.Values.Count > 0 && row.Values[0].Trim().StartsWith("Итого", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            recordNumber++;
            var errorsBefore = issues.Errors;
            var warningsBefore = issues.Warnings;

            if (row.Values.Count != header.Count)
            {
                var message = $"Количество колонок в строке ({row.Values.Count}) не совпадает с заголовком ({header.Count}).";
                message += row.Values.Count < header.Count
                    ? " Недостающие колонки считаются пустыми."
                    : " Лишние значения игнорируются.";
                issues.Error(IssueScope.Record, "ROW_COLUMN_COUNT", message, recordNumber, row.LineNumber);
            }

            foreach (var (rule, column) in matchedColumns)
            {
                var value = column < row.Values.Count ? row.Values[column] : string.Empty;
                FieldValueValidator.Validate(value, rule, recordNumber, row.LineNumber, issues);
            }

            CountRecord(run, issues, errorsBefore, warningsBefore);
        }

        run.TotalRecords = recordNumber;
        run.StructureSummary = $"{structurePrefix} · колонок: {header.Count} · записей: {recordNumber}";

        if (recordNumber == 0)
        {
            run.StructureValid = false;
            issues.Error(
                IssueScope.Structure,
                errorCodePrefix + "_NO_RECORDS",
                "В файле нет ни одной записи данных.",
                lineNumber: headerLine);
        }
    }

    private static void ValidateXml(byte[] bytes, ValidationProfile profile, ValidationRun run, IssueCollector issues)
    {
        var (text, encodingName, _) = TextFileDecoder.Decode(bytes);
        if (text.Contains('\0'))
        {
            AddBinaryError(encodingName, run, issues);
            return;
        }

        var recordNames = XmlFileReader.ResolveRecordElementNames(profile.RecordElements);
        var parse = XmlFileReader.Parse(text, recordNames);

        if (!parse.Parsed)
        {
            run.StructureValid = false;
            run.StructureSummary = $"Кодировка: {encodingName} · структура не распознана";
            issues.Error(
                IssueScope.Structure,
                parse.ErrorCode ?? "XML_MALFORMED",
                parse.ErrorMessage ?? "Не удалось разобрать XML.");
            return;
        }

        if (parse.Records.Count == 0)
        {
            run.StructureValid = false;
            run.StructureSummary = $"Кодировка: {encodingName} · корневой элемент: {parse.RootName} · записей: 0";
            issues.Error(IssueScope.Structure, "XML_RECORDS_NOT_FOUND", "В XML не найдены записи.");
            return;
        }

        var activeRules = profile.Rules
            .Where(r => r.IsEnabled)
            .OrderBy(r => r.SortOrder)
            .ThenBy(r => r.Id)
            .ToList();

        var matchers = activeRules
            .Select(rule => (Rule: rule, Matcher: new FieldMatcher(rule)))
            .ToList();

        // Схемная проверка: обязательное поле, отсутствующее во всех записях,
        // фиксируется один раз на уровне полей, а не в каждой записи.
        var presentRules = new HashSet<ValidationRule>();
        foreach (var (rule, matcher) in matchers)
        {
            var found = parse.Records.Any(record => record.Fields.Any(field => matcher.Matches(field)));
            if (found)
            {
                presentRules.Add(rule);
            }
            else if (rule.IsRequired)
            {
                issues.Error(
                    IssueScope.Header,
                    "HEADER_REQUIRED_MISSING",
                    $"Обязательное поле «{rule.FieldLabel}» не найдено ни в одной записи XML " +
                    $"(ожидается элемент/атрибут «{rule.FieldName}» или его синонимы).",
                    fieldName: rule.FieldLabel);
            }
        }

        var recordNumber = 0;
        foreach (var record in parse.Records)
        {
            recordNumber++;
            var errorsBefore = issues.Errors;
            var warningsBefore = issues.Warnings;

            foreach (var (rule, matcher) in matchers)
            {
                if (!presentRules.Contains(rule))
                {
                    continue;
                }

                var matches = record.Fields.Where(field => matcher.Matches(field)).ToList();
                var field = matches.FirstOrDefault(f => !string.IsNullOrWhiteSpace(f.Value)) ?? matches.FirstOrDefault();

                if (field is null)
                {
                    if (rule.IsRequired)
                    {
                        issues.Error(
                            IssueScope.Record,
                            "FIELD_MISSING",
                            $"В записи отсутствует обязательное поле «{rule.FieldLabel}».",
                            recordNumber,
                            record.LineNumber > 0 ? record.LineNumber : null,
                            rule.FieldLabel);
                    }

                    continue;
                }

                int? line = field.LineNumber > 0
                    ? field.LineNumber
                    : record.LineNumber > 0 ? record.LineNumber : null;
                FieldValueValidator.Validate(field.Value, rule, recordNumber, line, issues);
            }

            CountRecord(run, issues, errorsBefore, warningsBefore);
        }

        run.TotalRecords = recordNumber;
        run.StructureSummary =
            $"Кодировка: {encodingName} · корневой элемент: {parse.RootName} · записей: {recordNumber}";
    }

    private static void AddBinaryError(string encodingName, ValidationRun run, IssueCollector issues)
    {
        run.StructureValid = false;
        run.StructureSummary = $"Кодировка: {encodingName} · двоичные данные";
        issues.Error(
            IssueScope.Structure,
            "FILE_BINARY",
            "Файл содержит двоичные данные (нулевые байты) и не может быть проверен как текстовый.");
    }

    private static void CountRecord(ValidationRun run, IssueCollector issues, int errorsBefore, int warningsBefore)
    {
        if (issues.Errors > errorsBefore)
        {
            run.ErrorRecords++;
        }
        else if (issues.Warnings > warningsBefore)
        {
            run.WarningRecords++;
        }
        else
        {
            run.ValidRecords++;
        }
    }

    private static void Finish(ValidationRun run, IssueCollector collector)
    {
        collector.AddTruncatedNotice();

        run.ErrorsCount = collector.Errors;
        run.WarningsCount = collector.Warnings;
        run.Issues = collector.Issues.ToList();

        run.ErrorMessage = collector.StructureErrors.Count > 0
            ? Truncate(string.Join(Environment.NewLine, collector.StructureErrors.Take(10)), 4000)
            : run.StructureValid ? null : "Структура файла нарушена.";

        run.Status = !run.StructureValid || run.ErrorsCount > 0
            ? RunStatus.Failed
            : run.WarningsCount > 0
                ? RunStatus.PassedWithWarnings
                : RunStatus.Passed;
    }

    private static string DescribeDelimiter(char delimiter) => delimiter switch
    {
        '\t' => "TAB",
        _ => delimiter.ToString()
    };

    private static string Truncate(string value, int maxLength)
    {
        return value.Length <= maxLength ? value : value[..maxLength];
    }
}
