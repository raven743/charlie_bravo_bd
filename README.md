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
   - чеки с уникальным ID и реквизитами;
   - исходные реквизиты;
   - журнал результатов по строкам (успешно / предупреждение / ошибка).
4. Повторный импорт того же файла или чека с тем же `CheckUid` не создаёт дублей.
5. Кнопка **«Демо-данные»** импортирует примеры из `charlie_bravo_bd/Samples`.

Локальная БД создаётся автоматически:
`%LOCALAPPDATA%\CheckControl\checkcontrol.db`.

## Модуль Bravo — импорт XLSX/XML и первичная обработка (ТЗ 5.1)

| Требование ТЗ | Реализация |
|---|---|
| Таблицы импортированных файлов/пакетов | `ImportPackages` (`ImportPackage`) |
| Таблица чеков | `Receipts` (`Receipt`) |
| Таблица исходных реквизитов | `SourceRequisites` (`SourceRequisite`) |
| Уникальный идентификатор чека | `Receipt.CheckUid` — SHA-256 по ФН+ФД+ФПД+ИНН+дата+сумма+тип операции, уникальный индекс `UX_Receipts_CheckUid` |
| Механизм выявления повторного импорта | SHA-256 файла (`UX_ImportPackages_FileHash`) + отсев чеков по `CheckUid` |
| Дата/время, сумма, тип оплаты, СНО, НДС и реквизиты | поля `Receipt` (`SettlementDate`, `TotalSum`, `CashSum`, `ElectronicSum`, `TaxationSystem`, `VatSum`, ФД/ФПД/ФН/ККТ/ИНН, `OperationType`) |
| Источник импорта | `ImportPackage.FileName` / `SourceName` / `FileHash`, `RowLog.SourceFile` |
| Результат обработки строки: успешно / предупреждение / ошибка | `RowLogs` (`RowStatus`), счётчики `SuccessRecords` / `WarningRecords` / `ErrorRecords` |
| Импорт XLSX/XML | `XlsxFileParser` + `ReceiptFileParser` (XML/CSV) |

Схема БД также описана в `src/CheckControl.Core/Database/schema.sql`.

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
