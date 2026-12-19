# charlie_bravo_bd

Командный проект по **CheckControl** — локальному приложению анализа кассовых чеков.

## Состав репозитория

- `charlie_bravo_bd/` — **основное приложение** (WPF, .NET 10): выбор и импорт файлов XLSX/XML, пакеты импорта, чеки, журнал обработки строк. В `charlie_bravo_bd/DataBase/` — SQL-скрипты команды Charlie.
- `src/CheckControl.Core/` — модуль команды Bravo: модели, локальная БД SQLite (EF Core), импорт XLSX/XML/CSV.
- `src/CheckControl.App/` — отдельный WPF-интерфейс модуля Bravo (net10.0-windows).
- `charlie_bravo_bd.slnx` — общее решение.

## Как работает основное приложение

1. Запустите `charlie_bravo_bd`.
2. Нажмите **«Выбрать файлы XLSX/XML…»** — откроется диалог выбора файлов (можно выбрать сразу несколько).
3. Файлы импортируются в локальную БД SQLite, в таблицах появляются:
   - пакет импорта (файл, формат, хэш, дата, счётчики строк);
   - событие импорта (этап, уровень, пользователь, итог);
   - чеки с уникальным ID и реквизитами;
   - исходные реквизиты;
   - журнал результатов по строкам (успешно / предупреждение / ошибка).
4. При импорте выявляются **некорректные строки** (нет обязательного ФД, даты или суммы; неверный формат значений) — они не попадают в чеки, по ним показывается предупреждение и запись в журнале с типом «Некорректная строка».
5. Выявляются **дубликаты**:
   - файл уже импортирован (SHA-256 файла) — повторный импорт не выполняется;
   - чек уже есть в базе (совпадение `CheckUid`) — пропускается с предупреждением «Дубль ранее импортированного чека»;
   - чек повторяется внутри одного файла — пропускается с предупреждением «Дубль в файле»;
   - совпал ФН + ФД, но отличаются ФПД или сумма — чек импортируется с предупреждением о возможном дубле.
6. В журнале обработки строк есть фильтр (**Все строки / Только ошибки / Только предупреждения / Только дубли**), проблемные строки подсвечены цветом, счётчики ошибок, предупреждений и дублей видны в таблице пакетов и в заголовке вкладки.
7. Кнопка **«Демо-данные»** импортирует примеры из `charlie_bravo_bd/Samples`, включая `receipts_invalid.xlsx` с некорректными строками и дублями.

Локальная БД создаётся автоматически:
`%LOCALAPPDATA%\CheckControl\checkcontrol.db`.

## Схема БД (единая ER-диаграмма v2)

SQLite-схема `CheckControl.Core` приведена к ER-диаграмме v2: таблицы и колонки
именуются в `snake_case`, связи и назначение сохранены.

| Таблица ER v2 | Сущность EF | Назначение |
|---|---|---|
| `import_packages` | `ImportPackage` | пакеты импорта: файл, формат, SHA-256, дата, статус, счётчики строк |
| `import_logs` | `ImportLog` | события импорта: этап `Parse/Validate/Save`, уровень `Info/Warning/Error`, пользователь, итог |
| `row_logs` | `RowLog` | результат обработки строки: номер, фрагмент, `OK/Warning/Error`, сообщение |
| `receipts` | `Receipt` | чеки: `check_uid`, ФД/ФПД/ФН/ККТ/ИНН, дата, тип операции, суммы, СНО, статус проверки |
| `source_requisites` | `SourceRequisite` | исходные реквизиты чека: позиция, имя и значение поля, тип, признак ключа |
| `tax_checks` | `TaxCheck` | проверки СНО и НДС (модуль Golf) |
| `analytics_reports` | `AnalyticsReport` | сохранённые аналитические отчёты за период |
| `report_receipts` | `ReportReceipt` | связь «отчёт — чек» (составной первичный ключ) |

Связи: `import_packages 1→N import_logs`, `import_packages 1→N row_logs`,
`import_logs 1→N row_logs`, `import_packages 1→N receipts`,
`receipts 1→N source_requisites`, `receipts 1→N tax_checks`,
`analytics_reports N↔N receipts` через `report_receipts`.

Поля, необходимые модулю импорта, сохранены как расширения ER-схемы:
`row_logs.issue_type`, `row_logs.check_uid`, `receipts.taxpayer_name`,
`receipts.validation_message`, `receipts.row_hash` и счётчики пакета
(`imported_rows`, `warning_rows`, `duplicate_rows` и т. д.).

При первом запуске новой версии старая локальная БД обновляется автоматически:
таблицы предыдущей схемы переименовываются во временные `_legacy_*`, создаётся
новая схема, данные пакетов, чеков, реквизитов и журналов переносятся, после чего
временные таблицы удаляются.

## Модуль Bravo — импорт XLSX/XML и первичная обработка (ТЗ 5.1)

| Требование ТЗ | Реализация |
|---|---|
| Таблицы импортированных файлов/пакетов | `import_packages` (`ImportPackage`) |
| Таблица чеков | `receipts` (`Receipt`) |
| Таблица исходных реквизитов | `source_requisites` (`SourceRequisite`) |
| Журналы импорта и строк | `import_logs` (`ImportLog`) + `row_logs` (`RowLog`) |
| Уникальный идентификатор чека | `Receipt.CheckUid` — SHA-256 по ФН+ФД+ФПД+ИНН+дата+сумма+тип операции, уникальный индекс `ux_receipts_check_uid` |
| Механизм выявления повторного импорта | SHA-256 файла (`ux_import_packages_file_hash`) + отсев чеков по `CheckUid` + проверка пары ФН+ФД; повторы внутри файла и относительно БД различаются в `RowLog.IssueType` |
| Выявление некорректных строк | `ReceiptMapper.Map` (обязательные ФД, дата, сумма > 0; формат ФПД/ФН/ККТ/ИНН; суммы оплаты и НДС) → `RowLog` со статусом `Error` и типом `InvalidRow` |
| Выявление дубликатов | `RowLog` со статусом `Warning` и типами `DuplicateInFile`, `DuplicateImported`; дубли не попадают в `receipts`, счётчики в `ImportPackage.DuplicateRecords` |
| Дата/время, сумма, тип оплаты, СНО, НДС и реквизиты | поля `Receipt` (`SettlementDate`, `TotalSum`, `CashSum`, `ElectronicSum`, `TaxationSystem`, `VatSum`, ФД/ФПД/ФН/ККТ/ИНН, `OperationType`) |
| Источник импорта | `ImportPackage.FileName` / `SourceName` / `FileHash`, `RowLog.SourceFile` |
| Результат обработки строки: успешно / предупреждение / ошибка | `row_logs.status` (`OK/Warning/Error`), счётчики `SuccessRecords` / `WarningRecords` / `ErrorRecords` |
| Этап и уровень импорта | `import_logs.stage` (`Parse/Validate/Save`), `import_logs.level` (`Info/Warning/Error`) |
| Импорт XLSX/XML | `XlsxFileParser` + `ReceiptFileParser` (XML/CSV) |

Физическая схема SQLite описана в `src/CheckControl.Core/Database/schema.sql`.

## Сборка и запуск

Требуется .NET SDK 10.

```powershell
dotnet build .\charlie_bravo_bd\charlie_bravo_bd.csproj
dotnet run --project .\charlie_bravo_bd\charlie_bravo_bd.csproj
```

Модуль Bravo отдельным приложением:

```powershell
dotnet run --project .\src\CheckControl.App\CheckControl.App.csproj
```

## Дисклеймер

Приложение помогает выявлять ошибки в исходных данных и контролировать
финансовые показатели. Расчёты не позиционируются как способ обхода контроля ФНС
и не гарантируют отсутствие налоговых рисков.
