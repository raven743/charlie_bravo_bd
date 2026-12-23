using FileCheck.Core.Models;

namespace FileCheck.Core.Validation;

/// <summary>
/// Определяет, является ли файл выгрузкой ОФД (формат «Дата/время; ...; Итого; Тип налогообложения»).
/// Для таких файлов используется отдельный встроенный профиль, в котором ИНН пользователя необязателен.
/// </summary>
public static class OfdExportDetector
{
    public static bool IsOfdExport(string path)
    {
        if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
        {
            return false;
        }

        try
        {
            var format = FileFormatDetector.Detect(path);
            IReadOnlyList<string>? header = format switch
            {
                FileFormat.Csv => ReadCsvHeader(path),
                FileFormat.Xlsx => ReadXlsxHeader(path),
                _ => null
            };

            return header is not null && HasOfdSignature(header);
        }
        catch
        {
            return false;
        }
    }

    public static bool HasOfdSignature(IEnumerable<string> headerNames)
    {
        var keys = headerNames
            .Select(NameNormalizer.NormalizeName)
            .Where(k => k.Length > 0)
            .ToHashSet(StringComparer.Ordinal);

        if (keys.Count == 0)
        {
            return false;
        }

        // Характерные колонки выгрузки ОФД: «Дата/время», «Итого», «Тип налогообложения» / «РНМ».
        return keys.Contains("датавремя")
               && keys.Contains("итого")
               && (keys.Contains("типналогообложения") || keys.Contains("рнм"));
    }

    private static IReadOnlyList<string>? ReadCsvHeader(string path)
    {
        var bytes = File.ReadAllBytes(path);
        var (text, _, _) = TextFileDecoder.Decode(bytes);
        var parse = CsvFileReader.Parse(text);
        return parse.Success && parse.Rows.Count > 0 ? parse.Rows[0].Values : null;
    }

    private static IReadOnlyList<string>? ReadXlsxHeader(string path)
    {
        var parse = XlsxFileReader.Parse(File.ReadAllBytes(path));
        return parse.Success && parse.Rows.Count > 0 ? parse.Rows[0].Values : null;
    }
}
