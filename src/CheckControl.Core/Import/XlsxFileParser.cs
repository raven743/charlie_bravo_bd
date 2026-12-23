using System.Globalization;
using CheckControl.Core.Models;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Spreadsheet;

namespace CheckControl.Core.Import;

/// <summary>
/// Разбор XLSX: берётся первый лист, первая непустая строка — заголовки,
/// далее каждая строка превращается в набор «сырых» полей чека.
/// </summary>
public static class XlsxFileParser
{
    public static ParsedFile Parse(string path)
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

        var worksheetPart = (WorksheetPart)workbookPart.GetPartById(relationId);

        var worksheet = worksheetPart.Worksheet
            ?? throw new FormatException("XLSX: лист пуст.");

        var sheetData = worksheet.GetFirstChild<SheetData>()
            ?? throw new FormatException("XLSX: лист пуст.");

        var sharedStrings = workbookPart.SharedStringTablePart?.SharedStringTable?
            .Elements<SharedStringItem>()
            .Select(GetSharedStringText)
            .ToList() ?? new List<string>();

        var stylesheet = workbookPart.WorkbookStylesPart?.Stylesheet;

        var rows = sheetData.Elements<Row>().ToList();
        if (rows.Count < 2)
        {
            throw new FormatException("XLSX: нет строк с данными (нужна строка заголовков и хотя бы одна запись).");
        }

        var header = new Dictionary<int, string>();
        foreach (var cell in rows[0].Elements<Cell>())
        {
            var index = ColumnIndex(cell.CellReference?.Value);
            var text = CellText(cell, sharedStrings, stylesheet).Trim();
            if (index > 0 && text.Length > 0)
            {
                header[index] = text;
            }
        }

        if (header.Count == 0)
        {
            throw new FormatException("XLSX: не найдена строка заголовков.");
        }

        var parsed = new ParsedFile
        {
            Format = FileFormat.Xlsx,
            SourceName = "XLSX-файл"
        };

        for (var rowIndex = 1; rowIndex < rows.Count; rowIndex++)
        {
            var fields = new List<RawField>();

            foreach (var cell in rows[rowIndex].Elements<Cell>())
            {
                var index = ColumnIndex(cell.CellReference?.Value);
                if (index <= 0 || !header.TryGetValue(index, out var name))
                {
                    continue;
                }

                fields.Add(new RawField(name, CellText(cell, sharedStrings, stylesheet).Trim()));
            }

            if (fields.Count == 0 || fields.All(f => string.IsNullOrWhiteSpace(f.Value)))
            {
                continue;
            }

            // Итоговая строка выгрузки ОФД («Итого:; ...») не является чеком.
            if (fields[0].Value.Trim().StartsWith("Итого", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            var lineNumber = (int)(rows[rowIndex].RowIndex?.Value ?? (uint)(rowIndex + 1));
            parsed.Rows.Add(new ParsedRow
            {
                SourceLine = lineNumber,
                Fields = fields
            });
        }

        if (parsed.Rows.Count == 0)
        {
            throw new FormatException("XLSX: в файле нет ни одной записи.");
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
        }
        else if (cell.StyleIndex is not null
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

        // Стандартные встроенные коды дат и времени в Excel (14–22, 45–47)
        if ((numFmtId >= 14 && numFmtId <= 22) || (numFmtId >= 45 && numFmtId <= 47))
        {
            return true;
        }

        // Пользовательские форматы (numFmtId >= 164)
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
}
