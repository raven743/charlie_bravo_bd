-- CheckControl: схема локальной базы данных (SQLite).
-- Схема приведена к единой ER-диаграмме v2 (snake_case-таблицы и связи).
-- Приложение создаёт эту схему автоматически (EF Core, EnsureCreated);
-- файл служит документацией структуры БД.

-- Пакеты импорта (ER: IMPORT_PACKAGES)
CREATE TABLE import_packages (
    id                INTEGER PRIMARY KEY AUTOINCREMENT,
    file_name         TEXT    NOT NULL,
    format            TEXT    NOT NULL,          -- CSV | XML | XLSX
    file_size_bytes   INTEGER NOT NULL DEFAULT 0,
    file_hash         TEXT    NOT NULL,          -- SHA-256 содержимого файла
    imported_at       TEXT    NOT NULL,
    source_name       TEXT    NOT NULL,          -- источник импорта
    period_from       TEXT    NULL,
    period_to         TEXT    NULL,
    total_rows        INTEGER NOT NULL DEFAULT 0,
    imported_rows     INTEGER NOT NULL DEFAULT 0,
    rejected_rows     INTEGER NOT NULL DEFAULT 0,
    success_rows      INTEGER NOT NULL DEFAULT 0,
    warning_rows      INTEGER NOT NULL DEFAULT 0,
    error_rows        INTEGER NOT NULL DEFAULT 0,
    duplicate_rows    INTEGER NOT NULL DEFAULT 0,
    status            TEXT    NOT NULL,          -- Processing | Processed | PartiallyProcessed | Failed
    error_message     TEXT    NULL,
    comment           TEXT    NULL
);

CREATE UNIQUE INDEX ux_import_packages_file_hash ON import_packages (file_hash);
CREATE INDEX ix_import_packages_imported_at ON import_packages (imported_at);

-- События импорта (ER: IMPORT_LOGS)
CREATE TABLE import_logs (
    id                INTEGER PRIMARY KEY AUTOINCREMENT,
    package_id        INTEGER NOT NULL REFERENCES import_packages (id) ON DELETE CASCADE,
    event_time        TEXT    NOT NULL,
    level             TEXT    NOT NULL,          -- Info | Warning | Error
    stage             TEXT    NOT NULL,          -- Parse | Validate | Save
    operator_user     TEXT    NOT NULL,
    summary           TEXT    NULL
);

CREATE INDEX ix_import_logs_package_id ON import_logs (package_id);
CREATE INDEX ix_import_logs_event_time ON import_logs (event_time);

-- Журнал результатов обработки строк (ER: ROW_LOGS)
CREATE TABLE row_logs (
    id              INTEGER PRIMARY KEY AUTOINCREMENT,
    import_log_id   INTEGER NOT NULL REFERENCES import_logs (id) ON DELETE CASCADE,
    package_id      INTEGER NOT NULL REFERENCES import_packages (id) ON DELETE CASCADE,
    line_number     INTEGER NOT NULL,
    raw_snippet     TEXT    NULL,                -- краткий фрагмент исходной строки
    status          TEXT    NOT NULL,            -- OK | Warning | Error
    issue_type      TEXT    NOT NULL DEFAULT 'None', -- None | InvalidRow | DuplicateInFile | ...
    message         TEXT    NULL,
    check_uid       TEXT    NULL,
    source_file     TEXT    NOT NULL
);

CREATE INDEX ix_row_logs_package_id ON row_logs (package_id);
CREATE INDEX ix_row_logs_import_log_id ON row_logs (import_log_id);
CREATE INDEX ix_row_logs_status ON row_logs (status);
CREATE INDEX ix_row_logs_issue_type ON row_logs (issue_type);

-- Чеки (ER: RECEIPTS)
CREATE TABLE receipts (
    id                    INTEGER PRIMARY KEY AUTOINCREMENT,
    package_id            INTEGER NOT NULL REFERENCES import_packages (id) ON DELETE CASCADE,
    check_uid             TEXT    NOT NULL,      -- SHA-256 уникальный идентификатор чека
    fd_number             INTEGER NOT NULL,      -- ФД
    fpd_sign              TEXT    NOT NULL,      -- ФПД
    fn_number             TEXT    NOT NULL,      -- ФН
    kkt_reg_number        TEXT    NOT NULL,      -- рег. номер ККТ
    inn                   TEXT    NOT NULL,      -- ИНН
    taxpayer_name         TEXT    NULL,
    settlement_date       TEXT    NOT NULL,      -- дата и время чека
    operation_type        TEXT    NOT NULL,      -- Приход | Возврат прихода | Расход | Возврат расхода
    total_sum             TEXT    NOT NULL,      -- сумма чека
    cash_sum              TEXT    NOT NULL,      -- оплачено наличными
    electronic_sum        TEXT    NOT NULL,      -- оплачено электронными
    vat_sum               TEXT    NOT NULL,      -- сумма НДС
    taxation_system       TEXT    NULL,          -- СНО
    validation_status     TEXT    NOT NULL,      -- Valid | Warning | Error
    validation_message    TEXT    NULL,
    source_row_number     INTEGER NOT NULL,
    row_hash              TEXT    NOT NULL
);

CREATE UNIQUE INDEX ux_receipts_check_uid ON receipts (check_uid);
CREATE INDEX ix_receipts_package_id ON receipts (package_id);
CREATE INDEX ix_receipts_settlement_date ON receipts (settlement_date);
CREATE INDEX ix_receipts_fn_fd ON receipts (fn_number, fd_number);
CREATE INDEX ix_receipts_inn ON receipts (inn);
CREATE INDEX ix_receipts_row_hash ON receipts (row_hash);

-- Исходные реквизиты чеков (ER: SOURCE_REQUISITES)
CREATE TABLE source_requisites (
    id                INTEGER PRIMARY KEY AUTOINCREMENT,
    receipt_id        INTEGER NOT NULL REFERENCES receipts (id) ON DELETE CASCADE,
    position          INTEGER NOT NULL,
    raw_field_name    TEXT    NOT NULL,
    raw_field_value   TEXT    NULL,
    data_type         TEXT    NOT NULL,          -- string | decimal | integer | date
    source_file       TEXT    NULL,
    source_line       INTEGER NOT NULL DEFAULT 0,
    is_key            INTEGER NOT NULL DEFAULT 0,-- входит ли в ключ чека
    comment           TEXT    NULL
);

CREATE INDEX ix_source_requisites_receipt_id ON source_requisites (receipt_id);
CREATE INDEX ix_source_requisites_raw_field_name ON source_requisites (raw_field_name);

-- Проверки СНО и НДС (ER: TAX_CHECKS, модуль Golf)
CREATE TABLE tax_checks (
    id                INTEGER PRIMARY KEY AUTOINCREMENT,
    receipt_id        INTEGER NOT NULL REFERENCES receipts (id) ON DELETE CASCADE,
    expected_sno      TEXT    NULL,
    actual_sno        TEXT    NULL,
    calculated_vat    TEXT    NULL,
    is_compliant      INTEGER NOT NULL DEFAULT 0,
    violation_details TEXT    NULL,
    checked_at        TEXT    NOT NULL
);

CREATE INDEX ix_tax_checks_receipt_id ON tax_checks (receipt_id);

-- Сохранённые аналитические отчёты (ER: ANALYTICS_REPORTS)
CREATE TABLE analytics_reports (
    id            INTEGER PRIMARY KEY AUTOINCREMENT,
    report_name   TEXT    NOT NULL,
    period_from   TEXT    NOT NULL,
    period_to     TEXT    NOT NULL,
    total_revenue TEXT    NOT NULL,
    total_vat     TEXT    NOT NULL,
    created_at    TEXT    NOT NULL
);

CREATE INDEX ix_analytics_reports_created_at ON analytics_reports (created_at);

-- Связь отчётов и чеков (ER: REPORT_RECEIPTS)
CREATE TABLE report_receipts (
    report_id   INTEGER NOT NULL REFERENCES analytics_reports (id) ON DELETE CASCADE,
    receipt_id  INTEGER NOT NULL REFERENCES receipts (id) ON DELETE CASCADE,
    PRIMARY KEY (report_id, receipt_id)
);

CREATE INDEX ix_report_receipts_receipt_id ON report_receipts (receipt_id);
