-- Transport box fixtures (issue #4739). TransportBoxes is a `copy` table: the production copy is the first
-- choice. This file only adds a box for each state (New, Opened, InTransit, Received, Stocked) that has no box
-- after the copy. Fixture ids 900001+ (box), 900001+ (items, state logs). Idempotent: the fixture range is
-- deleted and re-created; a state is "missing" when no NON-fixture box has it.
-- The E2E doc names the states Created/Packed/Sent/Received/Stocked; the code enum is
-- New/Opened/InTransit/Received/Stocked (TransportBoxState), which is what is stored.
-- Only rows of the fixture boxes (ids >= 900000 AND code FXTnnn) are removed, never any other row.
DELETE FROM "TransportBoxStateLogs"
 WHERE "TransportBoxId" IN (SELECT "Id" FROM "TransportBoxes" WHERE "Id" >= 900000 AND "Code" LIKE 'FXT%');
DELETE FROM "TransportBoxItems"
 WHERE "TransportBoxId" IN (SELECT "Id" FROM "TransportBoxes" WHERE "Id" >= 900000 AND "Code" LIKE 'FXT%');
DELETE FROM "TransportBoxes" WHERE "Id" >= 900000 AND "Code" LIKE 'FXT%';

INSERT INTO "TransportBoxes" ("Id", "Code", "ConcurrencyStamp", "CreationTime", "DefaultReceiveState", "LastStateChanged", "Location", "State")
SELECT 900000 + s.n, 'FXT' || to_char(s.n, 'FM000'), md5('fixture-box-' || s.n), CURRENT_DATE::timestamp, 'Stocked', CURRENT_DATE::timestamp - make_interval(days => s.n),
       'Fixture shelf', s.state
FROM (VALUES (1, 'New'), (2, 'Opened'), (3, 'InTransit'), (4, 'Received'), (5, 'Stocked')) AS s(n, state)
WHERE NOT EXISTS (SELECT 1 FROM "TransportBoxes" b WHERE b."State" = s.state);

INSERT INTO "TransportBoxItems" ("Id", "Amount", "DateAdded", "ExpirationDate", "LotNumber", "ProductCode",
                                 "ProductName", "TransportBoxId", "UserAdded")
SELECT b."Id", 10, CURRENT_DATE::timestamp - interval '1 day', CURRENT_DATE + 365, 'FXT-LOT-' || to_char(b."Id" - 900000, 'FM000'),
       'AKL001', 'Fixture item', b."Id", 'staging-fixtures'
FROM "TransportBoxes" b WHERE b."Id" >= 900000 AND b."Code" LIKE 'FXT%';

INSERT INTO "TransportBoxStateLogs" ("Id", "Description", "State", "StateDate", "TransportBoxId", "User")
SELECT b."Id", 'Fixture state', CASE b."State" WHEN 'New' THEN 0 WHEN 'Opened' THEN 1 WHEN 'InTransit' THEN 2
                                                WHEN 'Received' THEN 3 ELSE 5 END,
       CURRENT_DATE::timestamp - interval '1 day', b."Id", 'staging-fixtures'
FROM "TransportBoxes" b WHERE b."Id" >= 900000 AND b."Code" LIKE 'FXT%';
