-- Issued invoices fixtures (issue #4739): 5 invented invoices, sync data, classification history (6 rows).
-- Fixture IDs: invoices FIXTURE-INV-000N, sync data 900001+, classification history cccccccc-0000-4000-8000-0000000000NN.
-- Replaces the whole content of IssuedInvoices, IssuedInvoiceSyncData and ClassificationHistory.
DELETE FROM "IssuedInvoiceSyncData";
DELETE FROM "IssuedInvoices";
DELETE FROM "ClassificationHistory";

INSERT INTO "IssuedInvoices"
  ("Id", "BillingMethod", "CreationTime", "Currency", "CustomerName", "DueDate", "ErrorMessage", "ErrorType",
   "ExtraProperties", "InvoiceDate", "IsSynced", "ItemsCount", "LastSyncTime", "Price", "PriceC",
   "ShippingMethod", "SyncHistoryCount", "TaxDate", "VarSymbol", "VatPayer")
SELECT 'FIXTURE-INV-' || to_char(n, 'FM0000'),
       n % 5,
       CURRENT_DATE::timestamp - make_interval(days => n * 6),
       'CZK',
       'Test Customer ' || to_char(n, 'FM00'),
       CURRENT_DATE::timestamp - make_interval(days => n * 6) + interval '14 days',
       CASE WHEN n = 5 THEN 'Invented sync error for the staging tests.' END,
       CASE WHEN n = 5 THEN 0 END,
       '{}',
       CURRENT_DATE::timestamp - make_interval(days => n * 6),
       (n <> 5),
       n + 1,
       CASE WHEN n <> 5 THEN CURRENT_DATE::timestamp - make_interval(days => n * 6) + interval '1 hour' END,
       100.00 * n,
       121.00 * n,
       n % 6,
       1,
       CURRENT_DATE::timestamp - make_interval(days => n * 6),
       9900000000 + n,
       true
FROM generate_series(1, 5) AS n;

INSERT INTO "IssuedInvoiceSyncData"
  ("Id", "AdapterResponse", "Data", "IsSuccess", "IssuedInvoiceId", "SyncTime")
SELECT 900000 + n,
       CASE WHEN n <> 5 THEN 'OK (fixture)' ELSE 'Failed (fixture)' END,
       '{"fixture":true}',
       (n <> 5),
       'FIXTURE-INV-' || to_char(n, 'FM0000'),
       CURRENT_DATE::timestamp - make_interval(days => n * 6) + interval '1 hour'
FROM generate_series(1, 5) AS n;

INSERT INTO "ClassificationHistory"
  ("Id", "AbraInvoiceId", "AccountingTemplateCode", "ClassificationRuleId", "CompanyName", "Department",
   "Description", "ErrorMessage", "InvoiceDate", "InvoiceNumber", "ProcessedBy", "Result", "Timestamp")
SELECT ('cccccccc-0000-4000-8000-0000000000' || to_char(n, 'FM00'))::uuid,
       'FIXTURE-ABRA-' || to_char(n, 'FM000'),
       CASE WHEN n % 3 <> 0 THEN 'TEST-TEMPLATE-' || (n % 3) END,
       NULL,
       'Test Supplier ' || to_char(((n - 1) % 3) + 1, 'FM00') || ' s.r.o.',
       CASE WHEN n % 3 = 1 THEN 'Test Department' END,
       'Invented received invoice ' || n || ' (fixture)',
       CASE WHEN n % 3 = 0 THEN 'Invented classification error.' END,
       CURRENT_DATE - n * 4,
       'FIXTURE-RI-' || to_char(n, 'FM000'),
       'staging-fixtures',
       CASE n % 3 WHEN 1 THEN 1 WHEN 2 THEN 2 ELSE 3 END,
       CURRENT_DATE::timestamp - make_interval(days => n * 4)
FROM generate_series(1, 6) AS n;
