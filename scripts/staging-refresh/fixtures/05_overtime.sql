-- Overtime fixtures (issue #4739): 2 invented employees with statements for the two previous calendar months.
-- Fixture PersonIds: dddddddd-0000-4000-8000-00000000000N. Replaces OvertimeAdjustments, OvertimeEmployees, OvertimeMonthlyStatements.
DELETE FROM "OvertimeAdjustments";
DELETE FROM "OvertimeMonthlyStatements";
DELETE FROM "OvertimeEmployees";

INSERT INTO "OvertimeEmployees" ("Id", "BaselineDate", "BaselineHours", "DisplayName", "IsActive", "PersonId")
SELECT 900000 + n,
       (date_trunc('month', CURRENT_DATE) - interval '6 months')::date,
       8.00 * n,
       'Test Employee ' || to_char(n, 'FM00'),
       true,
       ('dddddddd-0000-4000-8000-00000000000' || n)::uuid
FROM generate_series(1, 2) AS n;

INSERT INTO "OvertimeMonthlyStatements"
  ("Id", "BalanceAfter", "ClosedAtUtc", "ClosedBy", "CompTimeHours", "DeltaHours", "DoctorHours", "IsReviewed",
   "Month", "OtherAbsenceHours", "PersonId", "RequiredHours", "SickHours", "Status", "VacationHours",
   "WorkedHours", "Year")
SELECT 900000 + (n - 1) * 2 + k,
       8.00 * n + 2.00 * (3 - k + 1),
       CASE WHEN k = 1 THEN CURRENT_DATE::timestamp - make_interval(days => 20) END,
       CASE WHEN k = 1 THEN 'Test Admin' END,
       0, 2.00, 0, (k = 1),
       EXTRACT(MONTH FROM d)::int,
       0,
       ('dddddddd-0000-4000-8000-00000000000' || n)::uuid,
       160.00, 0,
       CASE WHEN k = 1 THEN 'Closed' ELSE 'Open' END,
       8.00, 154.00,
       EXTRACT(YEAR FROM d)::int
FROM generate_series(1, 2) AS n,
     generate_series(1, 2) AS k,
     LATERAL (SELECT (date_trunc('month', CURRENT_DATE) - make_interval(months => 3 - k))::date AS d) AS m(d);

INSERT INTO "OvertimeAdjustments" ("Id", "CreatedAtUtc", "CreatedBy", "Hours", "Month", "Note", "PersonId", "Type", "Year")
SELECT 900001, CURRENT_DATE::timestamp - interval '15 days', 'Test Admin', -4.00,
       EXTRACT(MONTH FROM (CURRENT_DATE - interval '1 month'))::int,
       'Invented payout (fixture)',
       'dddddddd-0000-4000-8000-000000000001'::uuid, 'Payout',
       EXTRACT(YEAR FROM (CURRENT_DATE - interval '1 month'))::int;
