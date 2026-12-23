"""Unit tests for verify.py (no database needed; DB parts use a fake connection)."""
import io
import json
import sys
import unittest
import urllib.error
from pathlib import Path
from unittest import mock

HERE = Path(__file__).resolve().parent
sys.path.insert(0, str(HERE))
import refresh  # noqa: E402
import verify  # noqa: E402


class CountTests(unittest.TestCase):
    def test_allowed_drift_has_a_floor(self):
        self.assertEqual(verify.allowed_drift(100, 0.5, 25), 25)
        self.assertEqual(verify.allowed_drift(100000, 0.5, 25), 500)

    def test_equal_and_small_difference_pass_large_fails(self):
        res = {r.name: r.status for r in verify.compare_counts({"A": 1000, "B": 1000, "C": 1000}, {"A": 1000, "B": 1010, "C": 1100}, 0.5, 25)}
        self.assertEqual(res, {"rows A": "OK", "rows B": "OK", "rows C": "FAILED"})

    def test_missing_staging_table_fails(self):
        self.assertEqual(verify.compare_counts({"A": 1}, {}, 0.5, 25)[0].status, "FAILED")

    def test_empty_staging_copy_fails(self):
        self.assertEqual(verify.compare_counts({"A": 5000}, {"A": 0}, 0.5, 25)[0].status, "FAILED")


class FakeConn:
    def __init__(self, counts, states=()):
        self.counts, self.states, self.sql = counts, states, []

    def execute(self, sql, params=None):
        self.sql.append(sql)
        outer = self

        class R:
            def fetchone(self_):
                for t, n in outer.counts.items():
                    if f'"{t}"' in sql:
                        return (n,)
                return (0,)

            def fetchall(self_):
                return [(s, 1) for s in outer.states]
        return R()


CLASSIFICATION = {"copy": ["TransportBoxes", "Products"], "personal": [], "staging_owned": [], "ignore": []}


class FixtureTests(unittest.TestCase):
    def test_fixture_tables_come_from_the_insert_statements(self):
        tables = verify.fixture_tables()
        self.assertIn("MeetingTranscripts", tables)
        self.assertIn("TransportBoxes", tables)

    def test_empty_fixture_table_fails_and_all_states_pass(self):
        conn = FakeConn({"MeetingTranscripts": 5}, states=verify.TRANSPORT_STATES)
        res = {r.name: r.status for r in verify.fixture_checks(conn, CLASSIFICATION)}
        self.assertEqual(res["fixture MeetingTranscripts"], "OK")
        self.assertEqual(res["fixture Packages"], "FAILED")  # no rows
        self.assertEqual(res["fixture transport box states"], "OK")
        self.assertNotIn("fixture TransportBoxes", res)  # copy table, covered by the row counts

    def test_missing_transport_state_fails(self):
        conn = FakeConn({}, states=("New", "Opened"))
        res = {r.name: r for r in verify.fixture_checks(conn, CLASSIFICATION)}
        self.assertEqual(res["fixture transport box states"].status, "FAILED")
        self.assertIn("Stocked", res["fixture transport box states"].detail)

    def test_fixture_boxes_are_not_counted_on_the_staging_side(self):
        conn = FakeConn({"TransportBoxes": 7})
        verify.count_tables(conn, ["TransportBoxes"], True)
        self.assertIn("FXT", conn.sql[0])
        conn = FakeConn({"TransportBoxes": 7})
        verify.count_tables(conn, ["TransportBoxes"], False)
        self.assertNotIn("FXT", conn.sql[0])


class SmokeTests(unittest.TestCase):
    def opener(self, answers):
        def op(req, timeout=0):
            path = req.full_url.split("stg.test", 1)[1]
            a = answers.get(path, (200, {"items": [1]}))
            if isinstance(a, Exception):
                raise a
            status, payload = a
            if status != 200:
                raise urllib.error.HTTPError(req.full_url, status, "x", {}, None)
            resp = mock.MagicMock()
            resp.__enter__.return_value = resp
            resp.status = 200
            resp.read.return_value = json.dumps(payload).encode()
            return resp
        return op

    ENV = {"STAGING_API_BEARER_TOKEN": "t"}

    def test_all_good(self):
        res = verify.smoke_checks("https://stg.test", self.ENV, self.opener({}))
        self.assertTrue(all(r.status == "OK" for r in res), [(r.name, r.detail) for r in res])
        self.assertEqual(len(res), 1 + len(verify.SMOKE_ENDPOINTS))

    def test_http_error_and_empty_data_fail(self):
        answers = {"/api/transport-boxes": (500, None), "/api/purchase-orders": (200, {"items": [], "totalCount": 0})}
        res = {r.name: r.status for r in verify.smoke_checks("https://stg.test", self.ENV, self.opener(answers))}
        self.assertEqual(res["API transport boxes"], "FAILED")
        self.assertEqual(res["API purchase orders"], "FAILED")
        self.assertEqual(res["API catalog list"], "OK")

    def test_network_error_fails(self):
        res = verify.smoke_checks("https://stg.test", self.ENV, self.opener({"/health": urllib.error.URLError("x")}))
        self.assertEqual(res[0].status, "FAILED")

    def test_missing_credentials_fail_every_api_call(self):
        res = verify.smoke_checks("https://stg.test", {}, self.opener({}))
        self.assertEqual([r.status for r in res], ["OK"] + ["FAILED"] * len(verify.SMOKE_ENDPOINTS))

    def test_has_data(self):
        self.assertTrue(verify.has_data([1]))
        self.assertTrue(verify.has_data({"items": [1]}))
        self.assertTrue(verify.has_data({"totalCount": 3}))
        self.assertFalse(verify.has_data({"items": [], "totalCount": 0}))
        self.assertFalse(verify.has_data(None))


class MockOrderTests(unittest.TestCase):
    def test_skipped_without_token(self):
        with mock.patch.dict("os.environ", {}, clear=True):
            self.assertEqual(verify.mock_order_check().status, "SKIPPED")

    def test_wrong_store_fails(self):
        class C:
            def __init__(self, token): pass
            def get(self, path, params=None):
                return {"data": {"contactInformation": {"eshopId": 269953}}}
        with mock.patch.dict("os.environ", {"SHOPTET_TEST_API_TOKEN": "x"}):
            self.assertEqual(verify.mock_order_check(C).status, "FAILED")

    def test_counts_batch(self):
        class C:
            def __init__(self, token): pass
            def get(self, path, params=None):
                if path == "/api/eshop":
                    return {"data": {"contactInformation": {"eshopId": 780175}}}
                return {"data": {"orders": [], "paginator": {"pageCount": 1}}}
        with mock.patch.dict("os.environ", {"SHOPTET_TEST_API_TOKEN": "x"}):
            self.assertEqual(verify.mock_order_check(C).status, "FAILED")  # no mock orders


class SummaryTests(unittest.TestCase):
    def test_summary_is_a_table_and_reports_failure(self):
        s = verify.render_summary([verify.Result("a", "OK", "1 rows"), verify.Result("b", "FAILED", "x"), verify.Result("c", "SKIPPED")])
        self.assertIn("| Check | Status | Detail |", s)
        self.assertIn("**FAILED**", s)
        self.assertIn("| b | FAILED | x |", s)

    def test_main_never_writes_to_the_databases(self):
        src = (Path(verify.__file__)).read_text()
        for word in ("INSERT INTO", "DELETE FROM", "TRUNCATE", "UPDATE "):
            self.assertNotIn(word, src.replace("INSERT\\s+INTO", ""), word)


if __name__ == "__main__":
    unittest.main()
