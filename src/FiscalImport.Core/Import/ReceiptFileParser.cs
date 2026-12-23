using System.Globalization;
using System.Text;
using System.Xml;
using System.Xml.Linq;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Spreadsheet;
using FiscalImport.Core.Models;

namespace FiscalImport.Core.Import;

/// <summary>Разбор файлов выгрузки чеков в форматах CSV, XML и XLSX.</summary>
public static class ReceiptFileParser
{
    private static readonly string[] ReceiptElementNames =
    {
        "receipt", "чек", "document", "документ", "check", "fiscaldocument", "фискальныйдокумент"
    };

    static ReceiptFileParser()
    {
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
    }

    public static ParsedFile Parse(string path, FileFormat format)
    {
        return format switch
        {
            FileFormat.Csv => ParseCsv(path),
            FileFormat.Xlsx => ParseXlsx(path),
            _ => ParseXml(path)
        };
    }

    private static ParsedFile ParseCsv(string path)
    {
        var text = ReadText(path, out _);
        if (string.IsNullOrWhiteSpace(text))
        {
            throw new FormatException("Файл пуст.");
        }

        var delimiter = CsvTokenizer.DetectDelimiter(text);
        var rows = CsvTokenizer.Parse(text, delimiter);
        if (rows.Count == 0)
        {
            throw new FormatException("Файл не содержит данных.");
        }

        var header = rows[0]
            .Select(h => h.Trim().TrimStart('\uFEFF'))
            .ToList();

        if (header.All(string.IsNullOrWhiteSpace))
        {
            throw new FormatException("Не найдена строка заголовков CSV.");
        }

        var parsed = new ParsedFile
        {
            Format = FileFormat.Csv,
            SourceName = "CSV-файл"
        };

        for (var rowIndex = 1; rowIndex < rows.Count; rowIndex++)
        {
            var values = rows[rowIndex];
            if (values.Count > 0 && IsTotalsRow(values[0]))
            {
                // Итоговая строка выгрузки ОФД («Итого:; ...») не является чеком.
                continue;
            }

            var fields = new List<RawField>();

            for (var column = 0; column < header.Count; column++)
            {
                var name = header[column];
                if (string.IsNullOrWhiteSpace(name))
                {
                    continue;
                }

                var value = column < values.Count ? values[column].Trim() : string.Empty;
                fields.Add(new RawField(name, value));
            }

            if (fields.All(f => string.IsNullOrWhiteSpace(f.Value)))
            {
                continue;
            }

            parsed.Rows.Add(new ParsedRow
            {
                SourceLine = rowIndex + 1,
                Fields = fields
            });
        }

        if (parsed.Rows.Count == 0)
        {
            throw new FormatException("В файле нет ни одной записи.");
        }

        return parsed;
    }

    private static ParsedFile ParseXlsx(string path)
    {
        using var document = SpreadsheetDocument.Open(path, false);

        var workbookPart = document.WorkbookPart
            ?? throw new FormatException("XLSX: не найдена книга.");
        var workbook = workbookPart.Workbook
            ?? throw new FormatException("XLSX: не найдено содержимое книги.");
        var sheet = workbook.Descendants<Sheet>().FirstOrDefault()
            ?? throw new FormatException("XLSX: в книге нет листов.");
        var relationId = sheet.Id?.Value
            ?? throw new FormatException("XLSX: лист не содержит ссылки на данные.");

        if (workbookPart.GetPartById(relationId) is not WorksheetPart worksheetPart)
        {
            throw new FormatException("XLSX: лист пуст.");
        }

        var worksheet = worksheetPart.Worksheet
            ?? throw new FormatException("XLSX: лист пуст.");
        var sheetData = worksheet.GetFirstChild<SheetData>()
            ?? throw new FormatException("XLSX: лист пуст.");

        var sharedStrings = workbookPart.SharedStringTablePart?.SharedStringTable?
            .Elements<SharedStringItem>()
            .Select(GetSharedStringText)
            .ToList() ?? new List<string>();
        var stylesheet = workbookPart.WorkbookStylesPart?.Stylesheet;

        // Оставляем только строки, в которых есть хотя бы одно непустое значение.
        var rows = new List<(int Line, Dictionary<int, string> Cells)>();
        var rowCounter = 0;
        foreach (var row in sheetData.Elements<Row>())
        {
            rowCounter++;
            var lineNumber = row.RowIndex?.Value is uint rowIndex && rowIndex > 0 ? (int)rowIndex : rowCounter;
            var cells = new Dictionary<int, string>();
            foreach (var cell in row.Elements<Cell>())
            {
                var index = ColumnIndex(cell.CellReference?.Value);
                if (index > 0)
                {
                    cells[index] = CellText(cell, sharedStrings, stylesheet).Trim();
                }
            }

            if (cells.Values.Any(v => !string.IsNullOrWhiteSpace(v)))
            {
                rows.Add((lineNumber, cells));
            }
        }

        if (rows.Count == 0)
        {
            throw new FormatException("XLSX: не найдена строка заголовков.");
        }

        var headerCells = rows[0].Cells;
        if (headerCells.Count == 0)
        {
            throw new FormatException("XLSX: не найдена строка заголовков.");
        }

        var parsed = new ParsedFile
        {
            Format = FileFormat.Xlsx,
            SourceName = "XLSX-файл"
        };

        var firstColumn = headerCells.Keys.Min();
        foreach (var (line, cells) in rows.Skip(1))
        {
            if (cells.TryGetValue(firstColumn, out var firstCell) && IsTotalsRow(firstCell))
            {
                // Итоговая строка выгрузки ОФД («Итого:; ...») не является чеком.
                continue;
            }

            var fields = new List<RawField>();
            foreach (var column in headerCells.Keys.OrderBy(k => k))
            {
                var name = headerCells[column];
                if (string.IsNullOrWhiteSpace(name))
                {
                    continue;
                }

                var value = cells.TryGetValue(column, out var cellValue) ? cellValue : string.Empty;
                fields.Add(new RawField(name, value));
            }

            if (fields.All(f => string.IsNullOrWhiteSpace(f.Value)))
            {
                continue;
            }

            parsed.Rows.Add(new ParsedRow
            {
                SourceLine = line,
                Fields = fields
            });
        }

        if (parsed.Rows.Count == 0)
        {
            throw new FormatException("В файле нет ни одной записи.");
        }

        return parsed;
    }

    private static string GetSharedStringText(SharedStringItem item)
    {
        if (item.Text is not null)
        {
            return item.Text.Text ?? string.Empty;
        }

        return string.Concat(item.Elements<Run>().Select(run => run.Text?.Text ?? string.Empty));
    }

    private static string CellText(Cell cell, IReadOnlyList<string> sharedStrings, Stylesheet? stylesheet)
    {
        var value = cell.CellValue?.InnerText ?? string.Empty;

        if (cell.DataType is not null)
        {
            if (cell.DataType.Value == CellValues.SharedString)
            {
                return int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var i)
                       && i >= 0 && i < sharedStrings.Count
                    ? sharedStrings[i]
                    : string.Empty;
            }

            if (cell.DataType.Value == CellValues.InlineString)
            {
                return cell.InlineString?.Text?.Text ?? value;
            }

            if (cell.DataType.Value == CellValues.Boolean)
            {
                return value == "1" ? "TRUE" : "FALSE";
            }

            return value;
        }

        if (cell.StyleIndex is not null
            && IsDateFormat(stylesheet, cell.StyleIndex.Value)
            && double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out var oaDate)
            && oaDate is > 0 and < 2958466)
        {
            return DateTime.FromOADate(oaDate).ToString("dd.MM.yyyy HH:mm:ss", CultureInfo.InvariantCulture);
        }

        return value;
    }

    private static bool IsDateFormat(Stylesheet? stylesheet, uint styleIndex)
    {
        var cellFormats = stylesheet?.CellFormats;
        if (cellFormats is null || styleIndex >= cellFormats.Count?.Value)
        {
            return false;
        }

        if (cellFormats.ElementAt((int)styleIndex) is not CellFormat cellFormat || cellFormat.NumberFormatId is null)
        {
            return false;
        }

        var numFmtId = cellFormat.NumberFormatId.Value;
        if ((numFmtId >= 14 && numFmtId <= 22) || (numFmtId >= 45 && numFmtId <= 47))
        {
            return true;
        }

        var numberingFormat = stylesheet?.NumberingFormats?
            .Elements<NumberingFormat>()
            .FirstOrDefault(nf => nf.NumberFormatId?.Value == numFmtId);
        var code = numberingFormat?.FormatCode?.Value;
        if (string.IsNullOrWhiteSpace(code))
        {
            return false;
        }

        var lower = code.ToLowerInvariant();
        return lower.Contains('y') || lower.Contains('d') || lower.Contains('h');
    }

    private static int ColumnIndex(string? reference)
    {
        if (string.IsNullOrEmpty(reference))
        {
            return 0;
        }

        var index = 0;
        foreach (var ch in reference)
        {
            if (ch is >= 'A' and <= 'Z')
            {
                index = index * 26 + (ch - 'A' + 1);
            }
            else if (ch is >= 'a' and <= 'z')
            {
                index = index * 26 + (ch - 'a' + 1);
            }
            else
            {
                break;
            }
        }

        return index;
    }

    private static ParsedFile ParseXml(string path)
    {
        XDocument document;
        using (var stream = File.OpenRead(path))
        {
            document = XDocument.Load(stream, LoadOptions.SetLineInfo);
        }

        var root = document.Root ?? throw new FormatException("XML-документ пуст.");

        var parsed = new ParsedFile
        {
            Format = FileFormat.Xml,
            SourceName = Attribute(root, "source", "operator", "источник", "оператор") ?? "XML-файл",
            PeriodFrom = ParseDate(Attribute(root, "periodFrom", "dateFrom", "началоПериода")),
            PeriodTo = ParseDate(Attribute(root, "periodTo", "dateTo", "конецПериода"))
        };

        var candidates = root.DescendantsAndSelf()
            .Where(IsReceiptElement)
            .Where(e => !e.Ancestors().Any(IsReceiptElement))
            .ToList();

        if (candidates.Count == 0)
        {
            // Файл может содержать один чек без обёртки <Receipt>.
            if (root.HasElements)
            {
                var childContainers = root.Elements().Where(e => e.HasElements).ToList();
                candidates.AddRange(childContainers.Count > 0 ? childContainers : new[] { root });
            }
            else
            {
                throw new FormatException("В XML не найдены записи чеков.");
            }
        }

        foreach (var element in candidates)
        {
            var fields = new List<RawField>();

            foreach (var attribute in element.Attributes())
            {
                if (!attribute.IsNamespaceDeclaration)
                {
                    fields.Add(new RawField("@" + attribute.Name.LocalName, attribute.Value.Trim()));
                }
            }

            foreach (var child in element.Elements())
            {
                Flatten(child, string.Empty, fields);
            }

            if (fields.Count == 0)
            {
                continue;
            }

            var lineInfo = (IXmlLineInfo)element;
            parsed.Rows.Add(new ParsedRow
            {
                SourceLine = lineInfo.HasLineInfo() ? lineInfo.LineNumber : parsed.Rows.Count + 1,
                Fields = fields
            });
        }

        if (parsed.Rows.Count == 0)
        {
            throw new FormatException("В XML не найдены реквизиты чеков.");
        }

        return parsed;
    }

    private static void Flatten(XElement element, string prefix, List<RawField> fields)
    {
        var name = string.IsNullOrEmpty(prefix)
            ? element.Name.LocalName
            : prefix + "." + element.Name.LocalName;

        if (element.HasElements)
        {
            foreach (var child in element.Elements())
            {
                Flatten(child, name, fields);
            }
        }
        else
        {
            fields.Add(new RawField(name, element.Value.Trim()));
        }

        foreach (var attribute in element.Attributes())
        {
            if (!attribute.IsNamespaceDeclaration)
            {
                fields.Add(new RawField(name + "@" + attribute.Name.LocalName, attribute.Value.Trim()));
            }
        }
    }

    private static bool IsReceiptElement(XElement element)
    {
        var name = element.Name.LocalName.ToLowerInvariant();
        return ReceiptElementNames.Contains(name);
    }

    private static string? Attribute(XElement element, params string[] names)
    {
        foreach (var attribute in element.Attributes())
        {
            if (names.Any(n => attribute.Name.LocalName.Equals(n, StringComparison.OrdinalIgnoreCase)))
            {
                return attribute.Value;
            }
        }

        return null;
    }

    private static DateTime? ParseDate(string? text)
    {
        return ReceiptMapper.TryParseDate(text, out var value) ? value : null;
    }

    private static bool IsTotalsRow(string? firstValue)
    {
        var text = (firstValue ?? string.Empty).Trim().TrimStart('\uFEFF').Trim();
        return text.StartsWith("Итого", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>Чтение файла: UTF-8/UTF-16 по BOM, иначе UTF-8, при ошибке — Windows-1251.</summary>
    private static string ReadText(string path, out byte[] bytes)
    {
        bytes = File.ReadAllBytes(path);

        if (bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF)
        {
            return Encoding.UTF8.GetString(bytes, 3, bytes.Length - 3);
        }

        if (bytes.Length >= 2 && bytes[0] == 0xFF && bytes[1] == 0xFE)
        {
            return Encoding.Unicode.GetString(bytes, 2, bytes.Length - 2);
        }

        if (bytes.Length >= 2 && bytes[0] == 0xFE && bytes[1] == 0xFF)
        {
            return Encoding.BigEndianUnicode.GetString(bytes, 2, bytes.Length - 2);
        }

        try
        {
            var strictUtf8 = new UTF8Encoding(false, true);
            return strictUtf8.GetString(bytes);
        }
        catch (DecoderFallbackException)
        {
            return Encoding.GetEncoding(1251).GetString(bytes);
        }
    }
}
