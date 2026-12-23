using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text.RegularExpressions;
using System.Windows;
using Microsoft.Data.Sqlite;
using CoreReceipt = CheckControl.Core.Models.Receipt;

namespace charlie_bravo_bd.Results
{
    public class CheckParameters
    {
        public string TaxSystem { get; set; } = string.Empty;
        public decimal? MinAmount { get; set; }
        public decimal? MaxAmount { get; set; }
        public decimal VatTolerance { get; set; }
        public DateTime? DateFrom { get; set; }
        public DateTime? DateTo { get; set; }
        public string FdNumberPattern { get; set; } = string.Empty;
        public bool CheckVat { get; set; }
        public bool CheckSno { get; set; }
    }

    public class SnoItem
    {
        public string Code { get; set; } = string.Empty;
        public string Name { get; set; } = string.Empty;
    }

    public partial class SettingsWindow : Window
    {
        private readonly string _dbPath;
        private readonly IReadOnlyList<Receipt> _receipts;
        private readonly bool _enforceForeignKeys;

        private static readonly IReadOnlyDictionary<string, string> SnoCodeToRuleName =
            new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["OSN"] = "ОСНО",
                ["USN_D"] = "УСН",
                ["USN_DR"] = "УСН",
                ["AUSN"] = "УСН",
                ["PSN"] = "ПСН",
                ["ESHN"] = "ЕСХН",
                ["NPD"] = "Без НДС"
            };

        public CheckParameters? Parameters { get; private set; }
        public event Action<CheckParameters, List<ValidationSummary>>? CheckCompleted;

        public SettingsWindow()
            : this(string.Empty, Array.Empty<Receipt>(), enforceForeignKeys: false)
        {
        }

        public SettingsWindow(
            string dbPath,
            IReadOnlyList<Receipt> receipts,
            bool enforceForeignKeys = false)
        {
            InitializeComponent();

            _dbPath = dbPath;
            _receipts = receipts ?? Array.Empty<Receipt>();
            _enforceForeignKeys = enforceForeignKeys;

            SnoComboBox.ItemsSource = new List<SnoItem>
            {
                new SnoItem { Code = "OSN",    Name = "ОСН" },
                new SnoItem { Code = "USN_D",  Name = "УСН «Доходы»" },
                new SnoItem { Code = "USN_DR", Name = "УСН «Доходы минус расходы»" },
                new SnoItem { Code = "AUSN",   Name = "АУСН" },
                new SnoItem { Code = "PSN",    Name = "ПСН" },
                new SnoItem { Code = "ESHN",   Name = "ЕСХН" },
                new SnoItem { Code = "NPD",    Name = "НПД" }
            };
            SnoComboBox.SelectedIndex = 0;
        }

        public static Receipt FromCoreReceipt(
            CoreReceipt receipt,
            long receiptId = 0,
            long batchId = 0,
            string vatRate = "",
            string cashierName = "",
            string inn = "") => new Receipt
        {
            ReceiptId = receiptId,
            BatchId = batchId,
            FiscalDocumentNumber = receipt.FiscalDocumentNumber.ToString(CultureInfo.InvariantCulture),
            ReceiptDateTime = receipt.SettlementDate,
            TotalAmount = receipt.TotalSum,
            VatAmount = receipt.VatSum,
            AppliedSno = receipt.TaxationSystem ?? string.Empty,
            VatRate = vatRate,
            CashierName = cashierName,
            Inn = inn
        };

        private void RunButton_Click(object sender, RoutedEventArgs e)
        {
            var p = CollectParameters();
            if (p == null) return;

            Parameters = p;
            ExecuteCheck(p, "Проверка запущена");
            RepeatButton.IsEnabled = true;
        }

        private void RepeatButton_Click(object sender, RoutedEventArgs e)
        {
            var p = CollectParameters();
            if (p == null) return;

            Parameters = p;
            ExecuteCheck(p, "Проверка повторена");
        }

        private void CloseButton_Click(object sender, RoutedEventArgs e)
        {
            Close();
        }

        private void ExecuteCheck(CheckParameters p, string title)
        {
            string expectedRuleSno = p.CheckSno && SnoCodeToRuleName.TryGetValue(p.TaxSystem, out var mapped)
                ? mapped
                : p.TaxSystem;

            var summaries = new List<ValidationSummary>();
            Regex? fdRegex = null;
            if (!string.IsNullOrWhiteSpace(p.FdNumberPattern))
            {
                try
                {
                    fdRegex = new Regex(p.FdNumberPattern);
                }
                catch (ArgumentException)
                {
                    Fail("Шаблон номера ФД — некорректное регулярное выражение.");
                    return;
                }
            }

            bool hasDb = !string.IsNullOrWhiteSpace(_dbPath);
            var validator = new ReceiptValidator(hasDb ? _dbPath : null);

            int totalIssues = 0;
            int savedCount = 0;
            string? dbError = null;

            foreach (var receipt in _receipts)
            {
                var summary = validator.Validate(receipt, expectedRuleSno, p.VatTolerance);
                ApplyExtraSettings(receipt, summary, p, fdRegex);

                if (hasDb && dbError == null)
                {
                    try
                    {
                        validator.SaveResult(receipt, summary, _enforceForeignKeys);
                        savedCount++;
                    }
                    catch (SqliteException ex)
                    {
                        dbError = ex.Message;
                    }
                }

                totalIssues += summary.Issues.Count;
                summaries.Add(summary);
            }

            CheckCompleted?.Invoke(p, summaries);

            string dbStatus = !hasDb
                ? "БД: не указана (сохранение пропущено)"
                : dbError == null
                    ? $"БД: сохранено {savedCount}/{_receipts.Count}"
                    : $"БД: ошибка сохранения ({dbError})";

            StatusTextBlock.Text =
                $"{title}.\n" +
                $"СНО: {p.TaxSystem} -> {expectedRuleSno}\n" +
                $"Чеков проверено: {_receipts.Count}, замечаний: {totalIssues}\n" +
                $"Сумма: {(p.MinAmount?.ToString(CultureInfo.InvariantCulture) ?? "—")} … {(p.MaxAmount?.ToString(CultureInfo.InvariantCulture) ?? "—")}\n" +
                $"Допуск НДС: {p.VatTolerance.ToString(CultureInfo.InvariantCulture)}\n" +
                $"Период: {(p.DateFrom?.ToString("dd.MM.yyyy") ?? "—")} … {(p.DateTo?.ToString("dd.MM.yyyy") ?? "—")}\n" +
                dbStatus;
        }

        private static void ApplyExtraSettings(
            Receipt receipt,
            ValidationSummary summary,
            CheckParameters p,
            Regex? fdRegex)
        {
            string docNumber = receipt.FiscalDocumentNumber ?? string.Empty;

            if (fdRegex != null && !fdRegex.IsMatch(docNumber))
            {
                summary.Issues.Add(new TaxIssue
                {
                    ReceiptNumber = docNumber,
                    ErrorCode = "FD_PATTERN_MISMATCH",
                    Message = $"Номер ФД '{docNumber}' не соответствует шаблону {p.FdNumberPattern}.",
                    Severity = "Error"
                });
            }

            if (receipt.TotalAmount.HasValue)
            {
                if (p.MinAmount.HasValue && receipt.TotalAmount.Value < p.MinAmount.Value)
                {
                    summary.Issues.Add(new TaxIssue
                    {
                        ReceiptNumber = docNumber,
                        ErrorCode = "AMOUNT_BELOW_MIN",
                        Message = $"Сумма {receipt.TotalAmount.Value} меньше минимума {p.MinAmount.Value}.",
                        Severity = "Warning"
                    });
                }

                if (p.MaxAmount.HasValue && receipt.TotalAmount.Value > p.MaxAmount.Value)
                {
                    summary.Issues.Add(new TaxIssue
                    {
                        ReceiptNumber = docNumber,
                        ErrorCode = "AMOUNT_ABOVE_MAX",
                        Message = $"Сумма {receipt.TotalAmount.Value} больше максимума {p.MaxAmount.Value}.",
                        Severity = "Warning"
                    });
                }
            }

            if (receipt.ReceiptDateTime.HasValue)
            {
                var date = receipt.ReceiptDateTime.Value.Date;
                if (p.DateFrom.HasValue && date < p.DateFrom.Value.Date)
                {
                    summary.Issues.Add(new TaxIssue
                    {
                        ReceiptNumber = docNumber,
                        ErrorCode = "DATE_BEFORE_RANGE",
                        Message = $"Дата чека {date:dd.MM.yyyy} раньше начала периода.",
                        Severity = "Warning"
                    });
                }

                if (p.DateTo.HasValue && date > p.DateTo.Value.Date)
                {
                    summary.Issues.Add(new TaxIssue
                    {
                        ReceiptNumber = docNumber,
                        ErrorCode = "DATE_AFTER_RANGE",
                        Message = $"Дата чека {date:dd.MM.yyyy} позже конца периода.",
                        Severity = "Warning"
                    });
                }
            }

            if (!p.CheckVat)
            {
                summary.Issues.RemoveAll(i =>
                    i.ErrorCode == "TAX_VAT_EMPTY" ||
                    i.ErrorCode == "TAX_VAT_INVALID" ||
                    i.ErrorCode == "VAT_EXCEEDS_TOTAL");
            }

            if (!p.CheckSno)
            {
                summary.Issues.RemoveAll(i =>
                    i.ErrorCode == "TAX_SNO_EMPTY" ||
                    i.ErrorCode == "TAX_SNO_MISMATCH" ||
                    i.ErrorCode == "TAX_SNO_UNKNOWN" ||
                    i.ErrorCode == "EMPTY_TAX_SYSTEM");
            }

            if (summary.IsValid)
            {
                summary.ResultStatus = 1;
            }
            else
            {
                bool hasError = false;
                foreach (var issue in summary.Issues)
                {
                    if (issue.Severity == "Error")
                    {
                        hasError = true;
                        break;
                    }
                }
                summary.ResultStatus = hasError ? 2 : 3;
            }
        }

        private CheckParameters? CollectParameters()
        {
            if (SnoComboBox.SelectedValue == null)
                return Fail("Выберите систему налогообложения.");

            if (!TryParseMoney(MinAmountTextBox.Text, out var min))
                return Fail("Минимальная сумма: введите число.");
            if (!TryParseMoney(MaxAmountTextBox.Text, out var max))
                return Fail("Максимальная сумма: введите число.");
            if (!TryParseMoney(VatToleranceTextBox.Text, out var tolNullable))
                return Fail("Допуск по НДС: введите число.");

            decimal tol = tolNullable ?? 0m;

            if ((min.HasValue && min < 0) || (max.HasValue && max < 0) || tol < 0)
                return Fail("Значения лимитов не могут быть отрицательными.");
            if (min.HasValue && max.HasValue && min > max)
                return Fail("Минимальная сумма больше максимальной.");

            DateTime? from = DateFromPicker.SelectedDate;
            DateTime? to = DateToPicker.SelectedDate;
            if (from.HasValue && to.HasValue && from > to)
                return Fail("Дата «с» позже даты «по».");

            string pattern = FdPatternTextBox.Text.Trim();
            if (pattern.Length > 0)
            {
                try { _ = new Regex(pattern); }
                catch (ArgumentException) { return Fail("Шаблон номера ФД — некорректное регулярное выражение."); }
            }

            return new CheckParameters
            {
                TaxSystem = (string)SnoComboBox.SelectedValue,
                MinAmount = min,
                MaxAmount = max,
                VatTolerance = tol,
                DateFrom = from,
                DateTo = to,
                FdNumberPattern = pattern,
                CheckVat = CheckVatCheckBox.IsChecked == true,
                CheckSno = CheckSnoCheckBox.IsChecked == true
            };
        }

        private static CheckParameters? Fail(string message)
        {
            MessageBox.Show(message, "Настройки проверки", MessageBoxButton.OK, MessageBoxImage.Warning);
            return null;
        }

        private static bool TryParseMoney(string text, out decimal? value)
        {
            value = null;
            if (string.IsNullOrWhiteSpace(text)) return true;

            if (decimal.TryParse(text.Trim().Replace(',', '.'),
                                 NumberStyles.Number, CultureInfo.InvariantCulture, out var d))
            {
                value = d;
                return true;
            }
            return false;
        }
    }
}
