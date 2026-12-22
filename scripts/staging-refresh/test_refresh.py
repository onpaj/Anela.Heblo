"""Tests for refresh.py. Run: python3 -m unittest scripts/staging-refresh/test_refresh.py

Pure tests always run. DB tests run only when PG_TEST_HOST/PORT/USER/PASSWORD are set and point
to a throw-away Postgres containing databases Heblo_V3 and Heblo_TST (never a real environment).
"""
import os
import re
import sys
import tempfile
import unittest
from pathlib import Path

HERE = Path(__file__).resolve().parent
sys.path.insert(0, str(HERE))
import refresh  # noqa: E402

REPO = HERE.parent.parent
SNAPSHOT = REPO / "backend/src/Anela.Heblo.Persistence/Migrations/ApplicationDbContextModelSnapshot.cs"
TABLES = HERE / "tables.yml"


class ClassificationTests(unittest.TestCase):
    def setUp(self):
        self.c = refresh.load_classification(TABLES)

    def test_every_ef_table_is_classified_exactly_once(self):
        model = set(re.findall(r'ToTable\("(\w+)"', SNAPSHOT.read_text(encoding="utf-8")))
        self.assertGreater(len(model), 90)
        self.assertEqual(refresh.find_unclassified(model, self.c), [])

    # Tables that exist in the databases but were removed from the EF model; allowed in `ignore` only.
    ORPHAN_TABLES = {"ProductIngredientOrders"}

    def test_orphan_tables_are_ignored(self):
        for t in self.ORPHAN_TABLES:
            self.assertEqual(refresh.classify(t, self.c), "ignore", t)

    def test_no_stale_explicit_entries(self):
        model = set(re.findall(r'ToTable\("(\w+)"', SNAPSHOT.read_text(encoding="utf-8")))
        explicit = {n for g in self.c.values() for n in g if not n.endswith("*")} - {"__EFMigrationsHistory"} - self.ORPHAN_TABLES
        self.assertEqual(sorted(explicit - model), [])

    def test_personal_tables_are_never_in_copy(self):
        for t in ("MeetingTranscripts", "IssuedInvoices", "Packages", "OvertimeEmployees",
                  "BankStatements", "SmartsuppMessages", "JournalEntries", "AppUsers"):
            self.assertNotEqual(refresh.classify(t, self.c), "copy", t)

    def test_person_like_columns_are_masked_or_reviewed(self):
        """Every copy-table column whose name looks personal/free-text must be on an allowlist."""
        text = SNAPSHOT.read_text(encoding="utf-8")
        cols = {}
        for block in re.split(r'modelBuilder\.Entity\("', text)[1:]:
            m = re.search(r'ToTable\("(\w+)"', block)
            if m:
                cols[m.group(1)] = re.findall(r'b\.Property<[^>]+>\("(\w+)"\)', block)
        for table in self.c["copy"]:
            rule = self.c["rules"].get(table)
            self.assertEqual(refresh.unreviewed_columns(cols[table], rule), [], table)
            if rule:
                self.assertLessEqual(rule["mask"] | rule["reviewed"], set(cols[table]), table)
                self.assertFalse(rule["mask"] & rule["reviewed"], table)

    def test_known_personal_columns_are_masked(self):
        for table, col in (("ManufactureOrderNotes", "Text"), ("ManufactureOrders", "CreatedByUser"),
                           ("StockTakingRecords", "User"), ("MarketingActions", "CreatedByUsername"),
                           ("PurchaseOrderHistory", "ChangedBy"), ("EcomailCampaigns", "FromEmail")):
            self.assertIn(col, self.c["rules"][table]["mask"])

    def test_unknown_table_detected(self):
        self.assertEqual(refresh.find_unclassified(["ManufactureOrders", "BrandNewTable"], self.c),
                         ["BrandNewTable"])

    def test_prefix_pattern(self):
        self.assertEqual(refresh.classify("OpenIddictTokens", self.c), "staging_owned")

    def test_duplicate_group_rejected(self):
        import tempfile
        with tempfile.NamedTemporaryFile("w", suffix=".yml", delete=False) as f:
            f.write("copy: [A]\npersonal: [A]\n")
        with self.assertRaises(refresh.RefreshError):
            refresh.load_classification(f.name)


class HelperTests(unittest.TestCase):
    def test_describe_sides(self):
        self.assertEqual(refresh.describe_sides("T", ["T"], []), "T (prod)")
        self.assertEqual(refresh.describe_sides("T", [], ["T"]), "T (staging)")
        self.assertEqual(refresh.describe_sides("T", ["T"], ["T"]), "T (prod, staging)")

    def test_parse_connection_string(self):
        kw = refresh.parse_connection_string("Host=h;Port=5432;Database=d;Username=u;Password=p;SSL Mode=Require")
        self.assertEqual(kw, {"host": "h", "port": "5432", "dbname": "d", "user": "u",
                              "password": "p", "sslmode": "verify-full", "sslrootcert": "system"})

    def test_tls_defaults_and_rules(self):
        base = "Host=h;Database=d;Username=u;Password=p"
        self.assertEqual(refresh.parse_connection_string(base)["sslmode"], "verify-full")
        self.assertEqual(refresh.parse_connection_string(base)["sslrootcert"], "system")
        self.assertEqual(refresh.parse_connection_string(base + ";SSL Mode=VerifyCA")["sslmode"], "verify-ca")
        self.assertEqual(refresh.parse_connection_string(base + ";SSL Mode=Require")["sslmode"], "verify-full")
        for bad in ("Disable", "Prefer", "Allow"):
            with self.assertRaises(refresh.RefreshError):
                refresh.parse_connection_string(base + ";SSL Mode=" + bad)

    def test_sslrootcert_override_and_missing_file(self):
        base = "Host=h;Database=d;Username=u;Password=p"
        with tempfile.NamedTemporaryFile("w", suffix=".pem") as f:
            kw = refresh.parse_connection_string(base, f.name)
            self.assertEqual(kw["sslrootcert"], f.name)
            self.assertEqual(kw["sslmode"], "verify-full")
        self.assertEqual(refresh.parse_connection_string(base, "system")["sslrootcert"], "system")
        self.assertEqual(refresh.parse_connection_string(base, "")["sslrootcert"], "system")
        with self.assertRaises(refresh.RefreshError):
            refresh.parse_connection_string(base, "/nonexistent/ca.pem")

    def test_unreviewed_person_like_column_is_a_plan_problem(self):
        src = {"id": ("int4",), "CreatedBy": ("text",)}
        dst = {"id": ("int4", False, True), "CreatedBy": ("text", False, True)}
        _, problems, _, _ = refresh.plan_table("t", src, dst)
        self.assertEqual(len(problems), 1)
        _, problems, _, _ = refresh.plan_table("t", src, dst, {"mask": {"CreatedBy"}, "reviewed": set()})
        self.assertEqual(problems, [])

    def test_env_missing_names_variables_only(self):
        with self.assertRaises(refresh.RefreshError) as cm:
            refresh.read_connection_strings({"PROD_DB_READONLY_CONNECTION_STRING": "Host=secret-host"})
        msg = str(cm.exception)
        self.assertIn("STAGING_DB_CONNECTION_STRING", msg)
        self.assertNotIn("secret-host", msg)

    def test_env_present(self):
        env = {"PROD_DB_READONLY_CONNECTION_STRING": "a", "STAGING_DB_CONNECTION_STRING": "b"}
        self.assertEqual(refresh.read_connection_strings(env), ("a", "b"))

    def test_parse_missing(self):
        with self.assertRaises(refresh.RefreshError):
            refresh.parse_connection_string("Host=h")

    def test_toposort(self):
        self.assertEqual(refresh.toposort(["c", "b", "a"], {"c": {"b"}, "b": {"a"}, "x": {"a"}}), ["a", "b", "c"])

    def test_toposort_cycle(self):
        with self.assertRaises(refresh.RefreshError):
            refresh.toposort(["a", "b"], {"a": {"b"}, "b": {"a"}})

    def test_plan_table(self):
        src = {"id": ("int4",), "n": ("text",), "old": ("text",)}
        dst = {"id": ("int4", False), "n": ("text", False), "new": ("text", False)}
        self.assertEqual(refresh.plan_table("t", src, dst), (["id", "n"], [], ["old"], ["new"]))
        dst["n"] = ("int4", False)
        dst["req"] = ("text", True)
        _, problems, _, _ = refresh.plan_table("t", src, dst)
        self.assertEqual(len(problems), 2)


PG = {k: os.environ.get("PG_TEST_" + k.upper()) for k in ("host", "port", "user", "password")}


class FkIntoCopyTests(unittest.TestCase):
    CLS = {"copy": ["Rules", "Other"], "personal": ["Hist"], "staging_owned": ["Own"], "ignore": ["Ign"],
           "rules": {}}
    PLAN = {"Rules": None, "Other": None}

    def split(self, edges):
        return refresh.split_fk_into_copy(edges, self.PLAN, self.CLS)

    def test_personal_child_is_truncated_not_blocking(self):
        personal, blockers = self.split([("Hist", "Rules")])
        self.assertEqual(personal, {"Hist": ["Rules"]})
        self.assertEqual(blockers, [])

    def test_staging_owned_ignore_and_unclassified_still_fail(self):
        for child in ("Own", "Ign", "Unknown"):
            personal, blockers = self.split([(child, "Rules")])
            self.assertEqual(personal, {})
            self.assertEqual(blockers, [(child, "Rules")])

    def test_table_referencing_truncated_personal_table_fails(self):
        for child in ("Own", "Ign", "Unknown"):
            personal, blockers = self.split([("Hist", "Rules"), (child, "Hist")])
            self.assertEqual(personal, {"Hist": ["Rules"]})
            self.assertEqual(blockers, [(child, "Hist")])

    def test_blocker_messages_name_the_parent_kind_and_list_all(self):
        personal, blockers = self.split([("Hist", "Rules"), ("Own", "Rules"), ("Ign", "Hist")])
        msg = refresh.describe_blockers(blockers, personal)
        self.assertIn("table Own references copy table Rules", msg)
        self.assertIn("table Ign references truncated personal table Hist", msg)

    def test_copy_child_and_unplanned_parent_ignored(self):
        self.assertEqual(self.split([("Other", "Rules"), ("Own", "Elsewhere")]), ({}, []))


@unittest.skipUnless(all(PG.values()), "PG_TEST_* not set")
class DatabaseTests(unittest.TestCase):
    CLS = {"copy": ["Parent", "Child"], "personal": ["Pers"], "staging_owned": ["AppUsers"], "ignore": [],
           "rules": {"Parent": {"mask": {"CreatedBy"}, "reviewed": set()}}}

    def conn(self, db, read_only=False):
        return refresh.connect({**{k: v for k, v in PG.items()}, "dbname": db}, read_only, "test")

    def setUp(self):
        ddl = ('DROP SCHEMA public CASCADE; CREATE SCHEMA public; '
               'CREATE TABLE "Parent"(id int GENERATED BY DEFAULT AS IDENTITY PRIMARY KEY, n text, "CreatedBy" text NOT NULL); '
               'CREATE TABLE "Child"(id serial PRIMARY KEY, pid int REFERENCES "Parent"(id), n text); '
               'CREATE TABLE "Pers"(id int, secret text); CREATE TABLE "AppUsers"(id int, name text);')
        for db in ("Heblo_V3", "Heblo_TST"):
            c = self.conn(db)
            c.execute(ddl)
            c.close()
        s, t = self.conn("Heblo_V3"), self.conn("Heblo_TST")
        s.execute('INSERT INTO "Parent"(n, "CreatedBy") SELECT \'p\'||g, \'Jan Novak\' FROM generate_series(1,50) g')
        s.execute('INSERT INTO "Child"(pid,n) SELECT g,\'c\' FROM generate_series(1,50) g')
        s.execute('INSERT INTO "Pers" VALUES (1,\'prod-secret\')')
        t.execute('INSERT INTO "Parent"(n, "CreatedBy") VALUES (\'stale\', \'s\')')
        t.execute('INSERT INTO "Pers" VALUES (9,\'staging-own\')')
        t.execute('INSERT INTO "AppUsers" VALUES (1,\'tester\')')
        s.close(); t.close()

    def run_refresh(self, dry, cls=None, dst_db="Heblo_TST"):
        src, dst = self.conn("Heblo_V3", True), self.conn(dst_db, dry)
        logs = []
        try:
            return refresh.run(cls or self.CLS, src, dst, dry, logs.append), logs
        finally:
            src.close(); dst.close()

    def q(self, sql, db="Heblo_TST"):
        c = self.conn(db)
        try:
            return c.execute(sql).fetchall()
        finally:
            c.close()

    def test_dry_run_writes_nothing(self):
        failures, logs = self.run_refresh(True)
        self.assertEqual(failures, [])
        self.assertEqual(self.q('SELECT count(*) FROM "Parent"'), [(1,)])
        self.assertTrue(any("DRY RUN" in l for l in logs))

    def test_real_copy(self):
        failures, logs = self.run_refresh(False)
        self.assertEqual(failures, [])
        self.assertEqual(self.q('SELECT count(*) FROM "Parent"'), [(50,)])
        self.assertEqual(self.q('SELECT count(*) FROM "Child"'), [(50,)])
        self.assertEqual(self.q('SELECT secret FROM "Pers"'), [("staging-own",)])
        self.assertEqual(self.q('SELECT DISTINCT "CreatedBy" FROM "Parent"'), [("",)])  # masked, never copied
        self.assertEqual(self.q('SELECT name FROM "AppUsers"'), [("tester",)])
        # sequence reset: next insert must not collide
        self.q('INSERT INTO "Parent"(n, "CreatedBy") VALUES (\'next\', \'\') RETURNING id')
        self.assertFalse(any("prod-secret" in l or "p1" in l for l in logs))

    def _add_fk_table(self, group):
        for db in ("Heblo_V3", "Heblo_TST"):
            c = self.conn(db)
            c.execute('CREATE TABLE "Hist"(id serial PRIMARY KEY, pid int REFERENCES "Parent"(id))')
            c.close()
        c = self.conn("Heblo_V3"); c.execute('INSERT INTO "Hist"(pid) VALUES (1)'); c.close()
        c = self.conn("Heblo_TST"); c.execute('INSERT INTO "Hist"(pid) VALUES (1)'); c.close()
        return {**self.CLS, group: self.CLS[group] + ["Hist"]}

    def test_personal_fk_table_is_truncated_not_copied(self):
        cls = self._add_fk_table("personal")
        failures, logs = self.run_refresh(True, cls)
        self.assertEqual(failures, [])
        self.assertTrue(any("Hist: truncated, not copied (FK to copy table Parent)" in l for l in logs))
        self.run_refresh(False, cls)
        self.assertEqual(self.q('SELECT count(*) FROM "Hist"'), [(0,)])
        self.assertEqual(self.q('SELECT count(*) FROM "Parent"'), [(50,)])

    def test_staging_owned_fk_table_still_fails(self):
        cls = self._add_fk_table("staging_owned")
        with self.assertRaises(refresh.RefreshError):
            self.run_refresh(False, cls)
        self.assertEqual(self.q('SELECT count(*) FROM "Hist"'), [(1,)])

    def test_unknown_table_fails_before_write(self):
        c = self.conn("Heblo_V3"); c.execute('CREATE TABLE "Surprise"(id int)'); c.close()
        with self.assertRaises(refresh.RefreshError):
            self.run_refresh(False)
        self.assertEqual(self.q('SELECT count(*) FROM "Parent"'), [(1,)])

    def test_unknown_table_error_names_sides(self):
        c = self.conn("Heblo_V3"); c.execute('CREATE TABLE "OnlyProd"(id int)'); c.close()
        c = self.conn("Heblo_TST"); c.execute('CREATE TABLE "OnlyStg"(id int)'); c.close()
        c = self.conn("Heblo_V3"); c.execute('CREATE TABLE "Both"(id int)'); c.close()
        c = self.conn("Heblo_TST"); c.execute('CREATE TABLE "Both"(id int)'); c.close()
        with self.assertRaises(refresh.RefreshError) as cm:
            self.run_refresh(False)
        msg = str(cm.exception)
        for part in ("Both (prod, staging)", "OnlyProd (prod)", "OnlyStg (staging)"):
            self.assertIn(part, msg)

    def test_refuses_wrong_target(self):
        with self.assertRaises(refresh.RefreshError):
            self.run_refresh(False, dst_db="Heblo_V3")

    def test_refuses_writable_source(self):
        src, dst = self.conn("Heblo_V3", False), self.conn("Heblo_TST", False)
        try:
            with self.assertRaises(refresh.RefreshError):
                refresh.assert_safety(src, dst, False)
        finally:
            src.close(); dst.close()

    def test_type_mismatch_aborts_before_any_write(self):
        c = self.conn("Heblo_TST"); c.execute('ALTER TABLE "Parent" ALTER COLUMN n TYPE varchar(50)'); c.close()
        cls = {**self.CLS, "copy": ["Parent"], "ignore": ["Child"]}
        with self.assertRaises(refresh.RefreshError):
            self.run_refresh(False, cls)
        self.assertEqual(self.q('SELECT count(*) FROM "Parent"'), [(1,)])
        failures, _ = self.run_refresh(True, cls)  # dry run reports instead of raising
        self.assertTrue(any("type mismatch" in f for f in failures))

    def test_unreviewed_person_column_aborts(self):
        cls = {**self.CLS, "rules": {}}  # CreatedBy neither masked nor reviewed
        with self.assertRaises(refresh.RefreshError):
            self.run_refresh(False, cls)
        self.assertEqual(self.q('SELECT count(*) FROM "Parent"'), [(1,)])

    def test_limited_role_still_sees_unknown_production_tables(self):
        """Read-only role with SELECT on copy tables only must still trigger the unknown-table guard."""
        c = self.conn("Heblo_V3")
        c.execute('DROP ROLE IF EXISTS refresh_ro')
        c.execute('CREATE ROLE refresh_ro LOGIN PASSWORD \'ropw\'')
        c.execute('GRANT USAGE ON SCHEMA public TO refresh_ro')
        c.execute('GRANT SELECT ON "Parent", "Child" TO refresh_ro')
        c.execute('CREATE TABLE "Surprise"(id int)')
        c.close()
        try:
            src = refresh.connect({**PG, "user": "refresh_ro", "password": "ropw", "dbname": "Heblo_V3"}, True, "t")
            self.assertIn("Surprise", refresh.list_tables(src))
            dst = self.conn("Heblo_TST")
            with self.assertRaises(refresh.RefreshError):
                refresh.run(self.CLS, src, dst, False, lambda m: None)
            src.close(); dst.close()
            self.assertEqual(self.q('SELECT count(*) FROM "Parent"'), [(1,)])
        finally:
            c = self.conn("Heblo_V3")
            c.execute('DROP OWNED BY refresh_ro'); c.execute('DROP ROLE refresh_ro')
            c.close()


class ConnectDiagnosticTests(unittest.TestCase):
    def test_connection_failure_reports_side_class_and_sqlstate_only(self):
        import types
        from unittest import mock
        class OperationalError(Exception):
            sqlstate = None
        err = OperationalError("connection to server at secret-host.example, user secretuser, db SecretDb failed")
        fake = types.SimpleNamespace(connect=mock.Mock(side_effect=err))  # psycopg may not be installed
        with mock.patch.dict(sys.modules, {"psycopg": fake}):
            with self.assertRaises(refresh.RefreshError) as ctx:
                refresh.connect({"host": "secret-host.example"}, True, "app", "production")
        msg = str(ctx.exception)
        self.assertIn("production", msg)
        self.assertIn("OperationalError", msg)
        self.assertIn("SQLSTATE n/a", msg)
        for secret in ("secret-host", "secretuser", "SecretDb"):
            self.assertNotIn(secret, msg)

    def test_describe_error_uses_valid_sqlstate_only(self):
        e = Exception("x")
        e.sqlstate = "28P01"
        self.assertEqual(refresh.describe_error(e), "Exception, SQLSTATE 28P01")
        e.sqlstate = "bad value with host"
        self.assertIn("SQLSTATE n/a", refresh.describe_error(e))


if __name__ == "__main__":
    unittest.main()
