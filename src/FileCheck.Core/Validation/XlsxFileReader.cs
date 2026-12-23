using System.Globalization;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Spreadsheet;

namespace FileCheck.Core.Validation;

internal sealed class XlsxParseResult
{
    public bool Success { get; init; } = true;

    public string? ErrorMessage { get; init; }

    public string SheetName { get; init; } = string.Empty;

    public List<CsvRawRow> Rows { get; init; } = new();
}

/// <summary>
/// Чтение первой книги XLSX: первый лист, первая непустая строка — заголовки,
/// остальные непустые строки — записи. Даты, сохранённые числом с форматом даты,
/// преобразуются в текст «dd.MM.yyyy HH:mm:ss».
/// </summary>
internal static class XlsxFileReader
{
    public static XlsxParseResult Parse(byte[] bytes)
    {
        try
        {
            using var stream = new MemoryStream(bytes, writable: false);
            using var document = SpreadsheetDocument.Open(stream, false);

            var workbookPart = document.WorkbookPart;
            var workbook = workbookPart?.Workbook;
            if (workbookPart is null || workbook is null)
            {
                return Fail("XLSX: не найдено содержимое книги.");
            }

            var sheet = workbook.Descendants<Sheet>().FirstOrDefault();
            if (sheet?.Id?.Value is not { Length: > 0 } relationId)
            {
                return Fail("XLSX: в книге нет листов.");
            }

            if (workbookPart.GetPartById(relationId) is not WorksheetPart worksheetPart
                || worksheetPart.Worksheet is not { } worksheet)
            {
                return Fail("XLSX: лист пуст.");
            }

            var sheetData = worksheet.GetFirstChild<SheetData>();
            if (sheetData is null)
            {
                return Fail("XLSX: лист пуст.");
            }

            var sharedStrings = workbookPart.SharedStringTablePart?.SharedStringTable?
                .Elements<SharedStringItem>()
                .Select(GetSharedStringText)
                .ToList() ?? new List<string>();

            var stylesheet = workbookPart.WorkbookStylesPart?.Stylesheet;

            var headerByIndex = new Dictionary<int, string>();
            var dataRows = new List<CsvRawRow>();
            var headerLine = 0;
            var rowCounter = 0;
            var headerCaptured = false;

            foreach (var row in sheetData.Elements<Row>())
            {
                rowCounter++;
                var lineNumber = row.RowIndex?.Value is uint rowIndex && rowIndex > 0
                    ? (int)rowIndex
                    : rowCounter;

                var cells = new Dictionary<int, string>();
                foreach (var cell in row.Elements<Cell>())
                {
                    var index = ColumnIndex(cell.CellReference?.Value);
                    if (index > 0)
                    {
                        cells[index] = CellText(cell, sharedStrings, stylesheet).Trim();
                    }
                }

                if (!headerCaptured)
                {
                    // Первая строка с непустыми значениями считается заголовком.
                    if (cells.Values.All(string.IsNullOrWhiteSpace))
                    {
                        continue;
                    }

                    headerCaptured = true;
                    headerLine = lineNumber;
                    foreach (var pair in cells)
                    {
                        if (!string.IsNullOrWhiteSpace(pair.Value))
                        {
                            headerByIndex[pair.Key] = pair.Value;
                        }
                    }

                    continue;
                }

                if (cells.Values.All(string.IsNullOrWhiteSpace))
                {
                    continue;
                }

                var maxIndex = headerByIndex.Count > 0 ? headerByIndex.Keys.Max() : 0;
                var values = new List<string>(maxIndex);
                for (var i = 1; i <= maxIndex; i++)
                {
                    values.Add(cells.TryGetValue(i, out var value) ? value : string.Empty);
                }

                dataRows.Add(new CsvRawRow(lineNumber, values));
            }

            if (!headerCaptured)
            {
                return new XlsxParseResult
                {
                    SheetName = sheet.Name?.Value ?? string.Empty,
                    Rows = new List<CsvRawRow>()
                };
            }

            var maxHeaderIndex = headerByIndex.Count > 0 ? headerByIndex.Keys.Max() : 0;
            var headerValues = new List<string>(maxHeaderIndex);
            for (var i = 1; i <= maxHeaderIndex; i++)
            {
                headerValues.Add(headerByIndex.TryGetValue(i, out var name) ? name : string.Empty);
            }

            var rows = new List<CsvRawRow> { new(headerLine, headerValues) };
            rows.AddRange(dataRows);

            return new XlsxParseResult
            {
                SheetName = sheet.Name?.Value ?? string.Empty,
                Rows = rows
            };
        }
        catch (Exception ex)
        {
            return Fail($"Не удалось прочитать XLSX: {ex.Message}");
        }
    }

    private static XlsxParseResult Fail(string message) => new()
    {
        Success = false,
        ErrorMessage = message
    };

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

        // Стандартные встроенные коды дат и времени в Excel (14–22, 45–47).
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
}
