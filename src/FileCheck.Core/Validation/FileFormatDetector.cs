using FileCheck.Core.Models;

namespace FileCheck.Core.Validation;

/// <summary>Определение формата файла по расширению, а для неизвестных расширений — по содержимому.</summary>
public static class FileFormatDetector
{
    public static FileFormat Detect(string path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            throw new ArgumentException("Не задан путь к файлу.", nameof(path));
        }

        var extension = Path.GetExtension(path).ToLowerInvariant();
        if (extension == ".xml")
        {
            return FileFormat.Xml;
        }

        if (extension is ".csv" or ".txt" or ".tsv")
        {
            return FileFormat.Csv;
        }

        if (extension is ".xlsx" or ".xlsm")
        {
            return FileFormat.Xlsx;
        }

        var bytes = File.ReadAllBytes(path);
        if (bytes.Length == 0)
        {
            return FileFormat.Csv;
        }

        // Сигнатура ZIP-контейнера Office Open XML.
        if (bytes.Length >= 4 && bytes[0] == (byte)'P' && bytes[1] == (byte)'K'
            && bytes[2] is 3 or 5 or 7 && bytes[3] is 4 or 6 or 8)
        {
            return FileFormat.Xlsx;
        }

        var (text, _, _) = TextFileDecoder.Decode(bytes);
        foreach (var ch in text)
        {
            if (char.IsWhiteSpace(ch) || ch == '\uFEFF')
            {
                continue;
            }

            return ch == '<' ? FileFormat.Xml : FileFormat.Csv;
        }

        return FileFormat.Csv;
    }
}
