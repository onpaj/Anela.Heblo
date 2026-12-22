"""Tests for fixtures.py and the SQL files in ./fixtures (issue #4739).
Run: python3 -m unittest scripts/staging-refresh/test_fixtures.py

Pure tests always run. DB tests run only when PG_TEST_HOST/PORT/USER/PASSWORD point to a throw-away
Postgres with a database Heblo_TST (never a real environment). They build the fixture tables from the EF
model snapshot (column names, types, nullability, defaults, unique indexes), so a column that no longer exists or a
new NOT NULL column without a default breaks the fixtures in CI.
"""
import os
import re
import sys
import unittest
from pathlib import Path
from urllib.parse import urlparse

HERE = Path(__file__).resolve().parent
sys.path.insert(0, str(HERE))
import fixtures  # noqa: E402
import refresh  # noqa: E402

REPO = HERE.parent.parent
SNAPSHOT = REPO / "backend/src/Anela.Heblo.Persistence/Migrations/ApplicationDbContextModelSnapshot.cs"
PG = {k: os.environ.get("PG_TEST_" + k.upper()) for k in ("host", "port", "user", "password")}

# Tables replaced completely by the fixtures (never copied from production: group `personal`).
REPLACED = ["MeetingTranscripts", "MeetingAccessGrants", "ProposedTasks", "SmartsuppContacts",
            "SmartsuppConversations", "SmartsuppConversationPresences", "SmartsuppMessages", "IssuedInvoices",
            "IssuedInvoiceSyncData", "ClassificationHistory", "Packages", "OvertimeEmployees",
            "OvertimeMonthlyStatements", "OvertimeAdjustments"]
# Copy tables: fixtures only add rows in the high id range.
SUPPLEMENTED = ["TransportBoxes", "TransportBoxItems", "TransportBoxStateLogs"]
# Foreign keys of the fixture tables (child table, column, parent table).
FOREIGN_KEYS = [("MeetingAccessGrants", "MeetingTranscriptId", "MeetingTranscripts"),
                ("ProposedTasks", "MeetingTranscriptId", "MeetingTranscripts"),
                ("SmartsuppConversations", "ContactId", "SmartsuppContacts"),
                ("SmartsuppMessages", "ConversationId", "SmartsuppConversations"),
                ("SmartsuppConversationPresences", "ConversationId", "SmartsuppConversations"),
                ("IssuedInvoiceSyncData", "IssuedInvoiceId", "IssuedInvoices"),
                ("TransportBoxItems", "TransportBoxId", "TransportBoxes"),
                ("TransportBoxStateLogs", "TransportBoxId", "TransportBoxes")]


def all_sql():
    return {f.name: f.read_text(encoding="utf-8") for f in fixtures.fixture_files()}


PHONE_LIKE = re.compile(r"\+\d{6,}|\b\d{3}[ -]\d{3}[ -]\d{3}\b|(?<![\w-])\d{9,}(?!\w)")


def strip_comments(sql):
    return "\n".join(l.split("--")[0] for l in sql.splitlines())


def non_example_emails(sql):
    return [e for e in re.findall(r"[\w.+-]+@[\w.-]+\.\w+", sql) if not e.lower().endswith("@example.com")]


def non_example_urls(sql):
    bad = []
    for url in re.findall(r"https?://[^\s'\"]+", sql):
        host = (urlparse(url).hostname or "").lower()
        if not (host == "example.com" or host.endswith(".example.com")):
            bad.append(url)
    return bad


def phone_like(sql):
    return PHONE_LIKE.findall(strip_comments(sql))


class FixtureContentTests(unittest.TestCase):
    def test_only_fictitious_emails_urls_and_numbers(self):
        for name, sql in all_sql().items():
            body = strip_comments(sql)
            self.assertEqual(non_example_emails(body), [], f"{name}: non-example e-mail address")
            self.assertEqual(non_example_urls(body), [], f"{name}: non-example URL")
            self.assertEqual(phone_like(body), [], f"{name}: phone-like number")

    def test_checks_reject_real_looking_values(self):
        self.assertEqual(non_example_emails("a@example.com.evil.org b@evil.org c@example.com"),
                         ["a@example.com.evil.org", "b@evil.org"])
        self.assertEqual(non_example_urls("https://example.com.evil.org/x http://evil.org/example.com/ "
                                          "https://shop.example.com/ok"),
                         ["https://example.com.evil.org/x", "http://evil.org/example.com/"])
        for bad in ("'777123456'", "'+420777123456'", "'777 123 456'", "'777-123-456'"):
            self.assertTrue(phone_like(bad), bad)
        self.assertEqual(phone_like("('aaaaaaaa-0000-4000-8000-0000000000' || 1, 900001, 2026000 + n)"), [])

    def test_touched_tables_are_personal_or_transport_boxes(self):
        import yaml
        data = yaml.safe_load((HERE / "tables.yml").read_text(encoding="utf-8"))
        personal = set(data["personal"])
        touched = set()
        for sql in all_sql().values():
            touched.update(fixtures.touched_tables(sql))
        self.assertEqual(touched - personal, set(SUPPLEMENTED))
        self.assertEqual(touched & personal, set(REPLACED))

    def test_no_production_connection_or_secret_names_in_fixtures_module(self):
        src = (HERE / "fixtures.py").read_text(encoding="utf-8")
        self.assertNotIn("ENV_SOURCE", src)

    def test_dates_are_relative_to_the_run_date(self):
        for name, sql in all_sql().items():
            body = strip_comments(sql)
            self.assertIsNone(re.search(r"'(19|20)\d\d-\d\d-\d\d", body), f"{name}: hard-coded date")

    def test_touched_tables_parser(self):
        sql = 'DELETE FROM "A";\nINSERT INTO "B" (x) SELECT 1;\n  DELETE FROM "A" WHERE 1=1;'
        self.assertEqual(fixtures.touched_tables(sql), ["A", "B"])


class GuardTests(unittest.TestCase):
    class Conn:
        def __init__(self, db, ro="on"):
            self.db, self.ro, self.sql = db, ro, []

        def execute(self, sql, *a):
            self.sql.append(sql)
            value = self.db if "current_database" in sql else self.ro
            return type("R", (), {"fetchone": lambda s: (value,)})()

    def test_target_must_be_heblo_tst(self):
        for bad in ("Heblo_V3", "postgres", "heblo_tst"):
            c = self.Conn(bad)
            with self.assertRaises(refresh.RefreshError):
                fixtures.run(c, True, log=lambda m: None)
            self.assertEqual(len(c.sql), 1)  # nothing but the database check ran

    def test_dry_run_refuses_a_writable_session(self):
        with self.assertRaisesRegex(refresh.RefreshError, "not read-only"):
            fixtures.run(self.Conn("Heblo_TST", "off"), True, log=lambda m: None)

    def test_missing_variable_is_named_without_values(self):
        import contextlib
        import io
        out = io.StringIO()
        old = os.environ.pop(refresh.ENV_TARGET, None)
        try:
            with contextlib.redirect_stdout(out):
                rc = fixtures.main(["--dry-run"])
        finally:
            if old is not None:
                os.environ[refresh.ENV_TARGET] = old
        self.assertEqual(rc, 1)
        self.assertIn(refresh.ENV_TARGET, out.getvalue())


# ---------------------------------------------------------------- DDL from the EF snapshot
def snapshot_ddl(tables):
    src = SNAPSHOT.read_text(encoding="utf-8")
    ddl = {}
    for block in re.split(r'modelBuilder\.Entity\("', src)[1:]:
        m = re.search(r'b\.ToTable\("(\w+)", "public"\)', block)
        if not m or m.group(1) not in tables or m.group(1) in ddl:
            continue
        table, body = m.group(1), block.split("b.ToTable", 1)[0]
        cols = {}
        for p in re.finditer(r'\bb\.Property<([^>]+)>\("(\w+)"\)(.*?);', body, re.S):
            clr, prop, rest = p.groups()
            ct = re.search(r'HasColumnType\("([^"]+)"\)', rest)
            name = (re.search(r'HasColumnName\("([^"]+)"\)', rest) or [None, prop])[1]
            if name in cols or not ct:
                continue
            required = "IsRequired()" in rest or (not clr.endswith("?") and clr != "string")
            identity = "ValueGeneratedOnAdd" in rest and ct.group(1) == "integer"
            default = ""
            dv = re.search(r'HasDefaultValue\(([^)]*)\)', rest)
            ds = re.search(r'HasDefaultValueSql\("((?:[^"\\]|\\.)*)"\)', rest)
            if dv:
                lit = dv.group(1)
                default = " DEFAULT " + ("'" + lit.split(".")[-1].strip('"') + "'" if "." in lit or '"' in lit else lit)
            elif ds:
                default = " DEFAULT " + ds.group(1).replace('\\"', '"')
            cols[name] = f'"{name}" {ct.group(1)}' + (" GENERATED BY DEFAULT AS IDENTITY" if identity else "") \
                + (" NOT NULL" if required else "") + (default if not identity else "")
        keys = re.search(r'b\.HasKey\("(\w+)"\)', body)
        pk = f', PRIMARY KEY ("{keys.group(1)}")' if keys else ""
        uniques = "".join(
            f', UNIQUE ({", ".join(chr(34) + c + chr(34) for c in re.findall(r"\"(\w+)\"", u.group(1)))})'
            for u in re.finditer(r'b\.HasIndex\(([^)]*)\)\s*\.IsUnique\(\)(?!\s*\.HasFilter)', body))
        ddl[table] = f'CREATE TABLE public."{table}" ({", ".join(cols.values())}{pk}{uniques});'
    missing = set(tables) - set(ddl)
    assert not missing, f"tables not found in the EF snapshot: {missing}"
    return ddl


@unittest.skipUnless(all(PG.values()), "PG_TEST_* not set")
class DatabaseTests(unittest.TestCase):
    def conn(self, read_only=False):
        return refresh.connect({**PG, "dbname": "Heblo_TST"}, read_only, "test-fixtures")

    def setUp(self):
        ddl = snapshot_ddl(REPLACED + SUPPLEMENTED)
        statements = ["DROP SCHEMA public CASCADE", "CREATE SCHEMA public"] + [ddl[t] for t in REPLACED + SUPPLEMENTED]
        statements += [f'ALTER TABLE public."{c}" ADD FOREIGN KEY ("{col}") REFERENCES public."{p}"'
                       f'("{ {"IssuedInvoiceSyncData": "Id"}.get(c, "Id") }")' for c, col, p in FOREIGN_KEYS]
        statements.append('CREATE TABLE "AppUsers"("Id" uuid PRIMARY KEY, "DisplayName" text NOT NULL, '
                          '"Email" text NOT NULL, "IsActive" boolean NOT NULL)')
        statements.append("INSERT INTO \"AppUsers\" VALUES ('11111111-0000-4000-8000-000000000001', 'Staging User A', "
                          "'a@staging.invalid', true), ('11111111-0000-4000-8000-000000000002', 'Staging User B', "
                          "'b@staging.invalid', false)")
        c = self.conn()
        for s in statements:
            c.execute(s)
        c.close()

    def apply(self, dry=False):
        c, logs = self.conn(dry), []
        try:
            return fixtures.run(c, dry, log=logs.append), logs
        finally:
            c.close()

    def q(self, sql):
        c = self.conn()
        try:
            return c.execute(sql).fetchall()
        finally:
            c.close()

    def snapshot_state(self):
        c = self.conn()
        try:
            return {t: refresh.table_hash(c, t) for t in REPLACED + SUPPLEMENTED}
        finally:
            c.close()

    def test_dry_run_writes_nothing(self):
        problems, logs = self.apply(dry=True)
        self.assertEqual(problems, [])
        self.assertTrue(any(l.startswith("PLAN 01_meetings.sql: replace MeetingTranscripts") for l in logs))
        self.assertEqual(self.q('SELECT count(*) FROM "MeetingTranscripts"'), [(0,)])
        self.assertIn(fixtures.CATALOG_NOTE, logs)

    def test_real_run_prints_the_catalog_note_too(self):
        self.assertIn(fixtures.CATALOG_NOTE, self.apply()[1])

    def test_apply_is_idempotent(self):
        self.apply()
        first = self.snapshot_state()
        self.apply()
        second = self.snapshot_state()
        self.assertEqual([t for t in first if first[t] != second[t]], [])

    def test_row_counts(self):
        self.apply()
        expected = {"MeetingTranscripts": 5, "ProposedTasks": 15, "SmartsuppContacts": 10,
                    "SmartsuppConversations": 10, "SmartsuppMessages": 30, "IssuedInvoices": 5,
                    "IssuedInvoiceSyncData": 5, "ClassificationHistory": 6, "Packages": 6, "OvertimeEmployees": 2,
                    "OvertimeMonthlyStatements": 4, "OvertimeAdjustments": 1}
        for table, n in expected.items():
            self.assertEqual(self.q(f'SELECT count(*) FROM "{table}"'), [(n,)], table)

    def test_grants_only_for_active_staging_users_and_users_untouched(self):
        self.apply()
        self.assertEqual(self.q('SELECT "UserEmail" FROM "MeetingAccessGrants"'), [("a@staging.invalid",)])
        self.assertEqual(self.q('SELECT count(*) FROM "AppUsers"'), [(2,)])

    def test_replaces_existing_content(self):
        c = self.conn()
        c.execute("INSERT INTO \"Packages\" (\"Id\", \"CreatedAt\", \"CustomerName\", \"OrderCode\", \"PackageNumber\", "
                  "\"PackedAt\", \"ShipmentGuid\", \"ShippingProviderCode\") VALUES (1, now(), 'old', 'o', 'p', now(), "
                  "'11111111-0000-4000-8000-000000000009', 'X')")
        c.close()
        self.apply()
        self.assertEqual(self.q('SELECT count(*) FROM "Packages" WHERE "Id" < 900000'), [(0,)])

    def test_dates_move_with_the_run_date(self):
        self.apply()
        # All relative dates must be within the last 100 days or the next year, never in a distant past.
        self.assertEqual(self.q('SELECT count(*) FROM "ClassificationHistory" WHERE "Timestamp" < now() - interval \'100 days\''), [(0,)])
        self.assertEqual(self.q('SELECT count(*) FROM "IssuedInvoices" WHERE "InvoiceDate" < now() - interval \'100 days\''), [(0,)])
        self.assertEqual(self.q('SELECT count(*) FROM "MeetingTranscripts" WHERE "ReceivedAt" < now() - interval \'100 days\''), [(0,)])

    def test_transport_boxes_only_missing_states_are_added(self):
        c = self.conn()
        c.execute("INSERT INTO \"TransportBoxes\" (\"Id\", \"DefaultReceiveState\", \"State\") VALUES (1, 'Stocked', 'Received'), "
                  "(2, 'Stocked', 'Stocked')")
        c.close()
        self.apply()
        self.apply()  # second run: same result
        states = dict(self.q('SELECT "State", count(*) FROM "TransportBoxes" GROUP BY 1'))
        self.assertEqual(states, {"New": 1, "Opened": 1, "InTransit": 1, "Received": 1, "Stocked": 1})
        self.assertEqual(self.q('SELECT count(*) FROM "TransportBoxes" WHERE "Id" < 900000'), [(2,)])

    def test_other_rows_in_the_fixture_id_range_are_never_deleted(self):
        c = self.conn()
        c.execute("INSERT INTO \"TransportBoxes\" (\"Id\", \"Code\", \"DefaultReceiveState\", \"State\") "
                  "VALUES (900100, 'B900100', 'Stocked', 'Closed')")
        c.close()
        self.apply()
        self.apply()
        self.assertEqual(self.q('SELECT count(*) FROM "TransportBoxes" WHERE "Id" = 900100'), [(1,)])

    def test_missing_table_is_a_problem_and_nothing_is_written(self):
        c = self.conn()
        c.execute('DROP TABLE "Packages"')
        c.close()
        problems, _ = self.apply()
        self.assertTrue(any("Packages" in p for p in problems))
        self.assertEqual(self.q('SELECT count(*) FROM "MeetingTranscripts"'), [(0,)])

    def test_failure_rolls_everything_back(self):
        c = self.conn()
        c.execute('ALTER TABLE "Packages" DROP COLUMN "TrackingNumber"')
        c.close()
        with self.assertRaises(refresh.RefreshError) as cm:
            self.apply()
        self.assertIn("rolled back", str(cm.exception))
        self.assertEqual(self.q('SELECT count(*) FROM "MeetingTranscripts"'), [(0,)])


if __name__ == "__main__":
    unittest.main()
