"""Pure tests (no database) for run-local.py and the database guards of refresh.py.
Run: python3 -m unittest scripts/staging-refresh/test_launcher.py
"""
import contextlib
import importlib.util
import io
import os
import sys
import unittest
from unittest import mock
from pathlib import Path

HERE = Path(__file__).resolve().parent
sys.path.insert(0, str(HERE))
import refresh  # noqa: E402

_spec = importlib.util.spec_from_file_location("run_local", HERE / "run-local.py")
run_local = importlib.util.module_from_spec(_spec)
_spec.loader.exec_module(run_local)

SECRET_PROD = "Host=hostP-9x;Database=Heblo_V3;Username=u;Password=pwP-9x"
SECRET_STG = "Host=hostS-9x;Database=Heblo_TST;Username=u;Password=pwS-9x"
ENV = {refresh.ENV_SOURCE: SECRET_PROD, refresh.ENV_TARGET: SECRET_STG}
LEAKS = ("9x",)


class FakeConn:
    def __init__(self, db, read_only="on"):
        self.db, self.read_only = db, read_only

    def execute(self, sql):
        value = self.db if "current_database" in sql else self.read_only
        return type("R", (), {"fetchone": lambda s: (value,)})()


class GuardTests(unittest.TestCase):
    def check(self, src_db, dst_db, dry_run=False):
        refresh.assert_safety(FakeConn(src_db), FakeConn(dst_db, "on" if dry_run else "off"), dry_run)

    def test_valid_pair_passes(self):
        self.check("Heblo_V3", "Heblo_TST")
        self.check("Heblo_V3", "Heblo_TST", dry_run=True)

    def test_target_must_be_heblo_tst(self):
        for bad in ("Heblo_V3", "postgres", "heblo_tst"):
            with self.assertRaises(refresh.RefreshError):
                self.check("Heblo_V3", bad)

    def test_target_is_never_production(self):
        with self.assertRaises(refresh.RefreshError):
            self.check("Heblo_TST", "Heblo_V3")

    def test_source_must_differ_from_target(self):
        with self.assertRaisesRegex(refresh.RefreshError, "same database"):
            self.check("Heblo_TST", "Heblo_TST")

    def test_source_must_be_production(self):
        with self.assertRaises(refresh.RefreshError):
            self.check("other_db", "Heblo_TST")


class LauncherTests(unittest.TestCase):
    def setUp(self):
        patcher = mock.patch.dict(os.environ)  # launcher writes the two variables into os.environ
        patcher.start()
        self.addCleanup(patcher.stop)

    def launch(self, argv, env=ENV, reader=None, refresh_rc=0):
        calls = []
        self.fixture_calls = []
        out = io.StringIO()
        with contextlib.redirect_stdout(out), contextlib.redirect_stderr(out):
            rc = run_local.main(argv, env=env, refresh_main=lambda a: calls.append(a) or refresh_rc,
                                reader=reader or (lambda v, n: "x"),
                                fixtures_main=lambda a: self.fixture_calls.append(a) or 0)
        return rc, calls, out.getvalue()

    def test_dry_run_is_default(self):
        rc, calls, _ = self.launch([])
        self.assertEqual((rc, calls), (0, [["--dry-run"]]))
        self.assertEqual(self.fixture_calls, [["--dry-run"]])  # all == db, then fixtures

    def test_sslrootcert_option_is_passed_on(self):
        self.assertEqual(self.launch(["--sslrootcert", "/ca/bundle.pem"])[1],
                         [["--dry-run", "--sslrootcert", "/ca/bundle.pem"]])

    def test_explicit_dry_run(self):
        self.assertEqual(self.launch(["--dry-run", "--steps", "db"])[1], [["--dry-run"]])

    def test_write_needs_explicit_flag(self):
        self.assertEqual(self.launch(["--write"])[1], [[]])

    def test_dry_run_and_write_are_exclusive(self):
        with self.assertRaises(SystemExit):
            self.launch(["--dry-run", "--write"])

    def test_steps_validated(self):
        for ok in ("all", "db", "fixtures"):
            self.assertEqual(self.launch(["--steps", ok])[0], 0)
        with self.assertRaises(SystemExit):
            self.launch(["--steps", "nonsense"])

    def test_verify_step_is_read_only_and_not_part_of_all(self):
        verify_calls = []
        out = io.StringIO()
        with contextlib.redirect_stdout(out):
            rc = run_local.main(["--steps", "verify", "--sslrootcert", "/ca.pem"], env=ENV, reader=lambda v, n: "x",
                                refresh_main=lambda a: self.fail("copy must not run"),
                                fixtures_main=lambda a: self.fail("fixtures must not run"),
                                verify_main=lambda a: verify_calls.append(a) or 0)
        self.assertEqual((rc, verify_calls), (0, [["--sslrootcert", "/ca.pem"]]))
        self.assertIn("read-only", out.getvalue())

    def test_verify_options_are_forwarded(self):
        calls = []
        with contextlib.redirect_stdout(io.StringIO()):
            rc = run_local.main(["--steps", "verify", "--summary-file", "s.md", "--api-url", "https://x.test",
                                 "--tolerance-percent", "1.5", "--tolerance-min-rows", "7"], env=ENV,
                                verify_main=lambda a: calls.append(a) or 0)
        self.assertEqual(rc, 0)
        self.assertEqual(calls, [["--summary-file", "s.md", "--api-url", "https://x.test",
                                  "--tolerance-percent", "1.5", "--tolerance-min-rows", "7"]])

    def test_verify_loads_shoptet_token_as_optional_secret(self):
        env = dict(ENV)
        env.pop("SHOPTET_TEST_API_TOKEN", None)
        seen = []

        def reader(vault, name):
            seen.append(name)
            if name == "SHOPTET-TEST-API-TOKEN":
                raise refresh.RefreshError("missing")
            return "x"
        with contextlib.redirect_stdout(io.StringIO()):
            rc = run_local.main(["--steps", "verify", "--key-vault", "kv"], env=env, reader=reader,
                                verify_main=lambda a: 0)
        self.assertEqual(rc, 0)  # a missing optional secret does not fail the launcher
        self.assertIn("SHOPTET-TEST-API-TOKEN", seen)

    def test_verify_step_rejects_write(self):
        out = io.StringIO()
        with contextlib.redirect_stdout(out):
            rc = run_local.main(["--steps", "verify", "--write"], env=ENV, reader=lambda v, n: "x",
                                verify_main=lambda a: self.fail("must not run"))
        self.assertEqual(rc, 1)

    def test_db_step_does_not_run_fixtures(self):
        rc, calls, _ = self.launch(["--steps", "db", "--write"])
        self.assertEqual((rc, calls, self.fixture_calls), (0, [[]], []))

    def test_fixtures_step_does_not_run_the_copy_and_needs_only_staging(self):
        rc, calls, _ = self.launch(["--steps", "fixtures", "--write"], env={refresh.ENV_TARGET: SECRET_STG})
        self.assertEqual((rc, calls, self.fixture_calls), (0, [], [[]]))

    def test_fixtures_step_never_resolves_production_from_key_vault(self):
        seen = []
        rc, _, _ = self.launch(["--steps", "fixtures", "--key-vault", "kv-x"], env={},
                               reader=lambda v, n: seen.append(n) or SECRET_STG)
        self.assertEqual((rc, seen), (0, ["STAGING-DB-CONNECTION-STRING"]))

    def test_fixtures_step_missing_staging_variable(self):
        rc, _, out = self.launch(["--steps", "fixtures"], env={refresh.ENV_SOURCE: SECRET_PROD})
        self.assertEqual((rc, self.fixture_calls), (1, []))
        self.assertIn(refresh.ENV_TARGET, out)

    def test_all_stops_before_fixtures_when_the_copy_fails(self):
        rc, calls, _ = self.launch(["--write"], refresh_rc=1)
        self.assertEqual((rc, self.fixture_calls), (1, []))

    def test_missing_variables_named_without_values(self):
        rc, calls, out = self.launch([], env={refresh.ENV_SOURCE: SECRET_PROD})
        self.assertEqual((rc, calls), (1, []))
        self.assertIn(refresh.ENV_TARGET, out)
        for leak in LEAKS:
            self.assertNotIn(leak, out)

    def test_help_prints_no_values(self):
        out = io.StringIO()
        os.environ.update(ENV)
        with contextlib.redirect_stdout(out), self.assertRaises(SystemExit):
            run_local.main(["--help"])
        for leak in LEAKS:
            self.assertNotIn(leak, out.getvalue())
        self.assertIn(refresh.ENV_SOURCE, out.getvalue())

    def test_key_vault_resolves_only_missing_variables_by_secret_name(self):
        seen = []

        def reader(vault, name):
            seen.append((vault, name))
            return SECRET_STG

        rc, calls, out = self.launch(["--key-vault", "kv-x"], env={refresh.ENV_SOURCE: SECRET_PROD}, reader=reader)
        self.assertEqual(rc, 0)
        self.assertEqual(seen, [("kv-x", "STAGING-DB-CONNECTION-STRING")])
        for leak in LEAKS:
            self.assertNotIn(leak, out)

    def test_key_vault_failure_withholds_details(self):
        class R:
            returncode, stdout, stderr = 1, "", "AuthError for host hostS-9x"
        with self.assertRaises(refresh.RefreshError) as cm:
            run_local.read_key_vault_secret("kv", "SOME-SECRET", runner=lambda *a, **k: R())
        self.assertNotIn("9x", str(cm.exception))
        self.assertIn("SOME-SECRET", str(cm.exception))

    def test_key_vault_command_has_no_value_in_arguments(self):
        captured = []

        class R:
            returncode, stdout, stderr = 0, "the-value\n", ""
        value = run_local.read_key_vault_secret("kv", "N", runner=lambda argv, **k: captured.append(argv) or R())
        self.assertEqual(value, "the-value")
        self.assertNotIn("the-value", " ".join(captured[0]))


if __name__ == "__main__":
    unittest.main()
