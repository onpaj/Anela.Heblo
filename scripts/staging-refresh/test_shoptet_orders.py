"""Pure tests (no network) for shoptet_orders.py. Run: python3 -m unittest scripts/staging-refresh/test_shoptet_orders.py"""
import contextlib
import importlib.util
import io
import random
import sys
import tempfile
import unittest
import unittest.mock
from datetime import datetime, timezone
from pathlib import Path

HERE = Path(__file__).resolve().parent
sys.path.insert(0, str(HERE))
import refresh  # noqa: E402
import shoptet_orders as so  # noqa: E402

_spec = importlib.util.spec_from_file_location("run_local", HERE / "run-local.py")
run_local = importlib.util.module_from_spec(_spec)
_spec.loader.exec_module(run_local)

NOW = datetime(2026, 12, 22, 12, 0, tzinfo=timezone.utc)
TOKEN = "tok-SECRET-9x"


def eshop(store_id=780175):
    return {"data": {"contactInformation": {"eshopId": store_id},
                     "orderStatuses": [{"id": -1, "name": "Nová"}, {"id": -2, "name": "Vyřizuje se"},
                                       {"id": -3, "name": "Vyřízena"}, {"id": -4, "name": "Stornována"}],
                     "paymentMethods": [{"guid": "p1", "name": "Dobírka"}],
                     "shippingMethods": {"retail": [{"guid": "s1", "name": "PPL"}], "wholesale": [{"guid": "s2", "name": "VO"}]}}}


class FakeClient:
    def __init__(self, store_id=780175, old_orders=(), details=None):
        self.store_id, self.old_orders, self.calls = store_id, list(old_orders), []
        self.details = DETAILS if details is None else details

    def get(self, path, params=None):
        return self.request("GET", path, params)

    def request(self, method, path, params=None, body=None):
        self.calls.append((method, path, body))
        if path == "/api/eshop":
            return eshop(self.store_id)
        if path == "/api/products":
            return {"data": {"products": [{"guid": "g1"}, {"guid": "g2"}], "paginator": {"pageCount": 1}}}
        if path == "/api/products/g1":
            return {"data": {"type": "product", "setItems": [], "variants": [
                {"code": "A1", "name": "Alpha", "price": "100.00", "vatRate": "21.00"},
                {"code": "B1", "name": "Beta", "price": "50.00", "vatRate": "21.00"}]}}
        if path == "/api/products/g2":
            return {"data": {"type": "product", "setItems": [], "variants": [
                {"code": "DRIFT", "name": "Drift", "price": "10.00", "vatRate": "21.00"}]}}
        if path == "/api/orders" and method == "GET":
            return {"data": {"orders": self.old_orders, "paginator": {"pageCount": 1}}}
        if method == "GET" and path.startswith("/api/orders/"):
            # real API shape: notes only with include=notes
            note = self.details.get(path.rsplit("/", 1)[1])
            order = {"code": path.rsplit("/", 1)[1]}
            if note is not None and (params or {}).get("include") == "notes":
                order["notes"] = {"eshopRemark": note}
            return {"data": {"order": order}}
        return {}

    def writes(self):
        return [c for c in self.calls if c[0] in ("POST", "DELETE")]


# Real API shape: the list has e-mail and customer remark only; the marker is only in the detail (include=notes).
OLD = [{"code": "1", "email": "mock+000001@example.com", "remark": ""},
       {"code": "2", "email": "real@customer.cz", "remark": "MOCK-STAGING-REFRESH"},
       {"code": "3", "email": "mock+000003@example.com", "remark": "MOCK-STAGING-REFRESH"}]
DETAILS = {"1": "MOCK-STAGING-REFRESH", "2": "MOCK-STAGING-REFRESH", "3": "something else"}
WEIGHTS = {"A1": 90, "B1": 10, "DRIFT": 5, "NOT_IN_STORE": 7}
ABRA = ["A1", "B1", "NOT_IN_STORE"]


def go(client, dry_run=True, days=3, per_day=4):
    out = []
    n = so.run(client, WEIGHTS, ABRA, days, per_day, dry_run, seed=1, now=NOW, log=out.append)
    return n, out


class GuardTests(unittest.TestCase):
    def test_wrong_store_is_refused_before_anything_else(self):
        c = FakeClient(store_id=269953)
        with self.assertRaises(refresh.RefreshError) as e:
            go(c, dry_run=False)
        self.assertIn("269953", str(e.exception))
        self.assertEqual([("GET", "/api/eshop", None)], c.calls)

    def test_missing_store_id_is_refused(self):
        with self.assertRaises(refresh.RefreshError):
            so.assert_test_store({"data": {}})

    def test_dry_run_writes_nothing(self):
        c = FakeClient(old_orders=OLD)
        n, out = go(c)
        self.assertEqual(0, n)
        self.assertEqual([], c.writes())
        self.assertIn("DRY RUN: no write performed.", out)

    def test_missing_token_names_the_variable_only(self):
        with self.assertRaises(refresh.RefreshError) as e:
            so.Client("")
        self.assertIn(so.ENV_TOKEN, str(e.exception))


class BatchTests(unittest.TestCase):
    def test_only_marked_mock_orders_are_deleted(self):
        c = FakeClient(old_orders=OLD)
        go(c, dry_run=False)
        self.assertEqual(["/api/orders/1"], [p for m, p, _ in c.writes() if m == "DELETE"])

    def test_marker_is_read_from_detail_notes_not_list_remark(self):
        c = FakeClient(old_orders=OLD)
        self.assertEqual(["1"], so.find_previous_batch(c))
        gets = [(p, bool(x)) for m, p, x in c.calls if m == "GET" and p.startswith("/api/orders/")]
        self.assertEqual(["/api/orders/1", "/api/orders/3"], [p for p, _ in gets])  # real-email order never fetched

    def test_detail_without_notes_is_not_a_match(self):
        c = FakeClient(old_orders=OLD[:1], details={})
        self.assertEqual([], so.find_previous_batch(c))

    def test_delete_comes_before_create_and_count_is_exact(self):
        c = FakeClient(old_orders=OLD)
        n, _ = go(c, dry_run=False, days=3, per_day=4)
        methods = [m for m, _, _ in c.writes()]
        self.assertEqual(12, n)
        self.assertEqual(["DELETE"] + ["POST"] * 12, methods)

    def test_orders_are_marked_fictitious_and_back_dated(self):
        c = FakeClient()
        go(c, dry_run=False, days=3, per_day=4)
        posts = [b["data"] for m, _, b in c.writes()]
        self.assertEqual(12, len({p["externalCode"] for p in posts}))
        for p in posts:
            self.assertTrue(p["externalCode"].startswith("MOCK-STG-"))
            self.assertRegex(p["email"], r"^mock\+\d+@example\.com$")
            self.assertEqual("MOCK-STAGING-REFRESH", p["notes"]["eshopRemark"])
            self.assertTrue(p["creationTime"].endswith("+0000"))
            t = datetime.strptime(p["creationTime"], "%Y-%m-%dT%H:%M:%S%z")
            self.assertTrue(1 <= (NOW - t).days + 1 <= 4)
            self.assertTrue(1 <= len([i for i in p["items"] if i["itemType"] == "product"]) <= 5)
            self.assertTrue(all(isinstance(i["amount"], str) and isinstance(i["itemPriceWithVat"], str) for i in p["items"]))

    def test_only_codes_in_store_and_abra_are_used_and_skipped_are_listed(self):
        c = FakeClient()
        _, out = go(c, dry_run=False)
        used = {i["code"] for _, _, b in c.writes() for i in b["data"]["items"] if i["itemType"] == "product"}
        self.assertTrue(used <= {"A1", "B1"})
        self.assertTrue(any("Skipped codes: DRIFT, NOT_IN_STORE" in line for line in out))

    def test_same_seed_gives_same_plan(self):
        a, b = FakeClient(), FakeClient()
        go(a, dry_run=False)
        go(b, dry_run=False)
        self.assertEqual(a.writes(), b.writes())

    def test_no_common_code_fails(self):
        with self.assertRaises(refresh.RefreshError):
            so.pick_usable({"A1": {}}, ["B1"], {"A1": 1})

    def test_status_mix_is_mostly_completed(self):
        st = so.resolve_statuses(eshop())
        self.assertEqual({"completed": -3, "processing": -2, "new": -1, "cancelled": -4}, st)
        orders = so.build_plan(50, 20, NOW, random.Random(3), st, {"A1": 1}, {"A1": {"name": "x", "price": "1.00", "vat": "21"}},
                               [{"guid": "p"}], [{"guid": "s"}])
        done = sum(1 for o in orders if o["data"]["statusId"] == -3)
        self.assertGreater(done / len(orders), 0.7)


class InputTests(unittest.TestCase):
    def test_weights_and_codes_files(self):
        with tempfile.TemporaryDirectory() as d:
            w, a, b = Path(d, "w.csv"), Path(d, "a.csv"), Path(d, "b.txt")
            w.write_text("code,quantity\nA1,5\nA1,5\nB1,0\n", encoding="utf-8")
            a.write_text("code,name\nA1,x\nB1,y\n", encoding="utf-8")
            b.write_text("A1\nB1\n", encoding="utf-8")
            self.assertEqual({"A1": 10.0}, so.read_weights(w))
            self.assertEqual(["A1", "B1"], so.read_codes(a))
            self.assertEqual(["A1", "B1"], so.read_codes(b))

    def test_main_is_dry_run_by_default_and_never_prints_the_token(self):
        seen = {}

        def factory(token):
            seen["token"] = token
            return FakeClient(old_orders=OLD)

        with tempfile.TemporaryDirectory() as d:
            w, a = Path(d, "w.csv"), Path(d, "a.csv")
            w.write_text("code,quantity\nA1,5\n", encoding="utf-8")
            a.write_text("A1\n", encoding="utf-8")
            buf = io.StringIO()
            with contextlib.redirect_stdout(buf), unittest.mock.patch.dict("os.environ", {so.ENV_TOKEN: TOKEN}):
                rc = so.main(["--weights-file", str(w), "--abra-codes-file", str(a), "--days", "2", "--per-day", "2"], factory)
        self.assertEqual(0, rc)
        self.assertEqual(TOKEN, seen["token"])
        self.assertNotIn("9x", buf.getvalue())
        self.assertIn("DRY RUN", buf.getvalue())


class LauncherTests(unittest.TestCase):
    def test_shoptet_step_needs_only_the_token_and_defaults_to_dry_run(self):
        calls = []
        buf = io.StringIO()
        with contextlib.redirect_stdout(buf):
            rc = run_local.main(["--steps", "shoptet", "--weights-file", "w.csv", "--abra-codes-file", "a.csv"],
                                env={so.ENV_TOKEN: TOKEN}, shoptet_main=lambda argv: calls.append(argv) or 0,
                                refresh_main=lambda a: self.fail("db step must not run"),
                                fixtures_main=lambda a: self.fail("fixtures step must not run"))
        self.assertEqual(0, rc)
        self.assertNotIn("--write", calls[0])
        self.assertNotIn("9x", buf.getvalue())

    def test_shoptet_step_without_token_or_files_fails(self):
        for argv, env in ((["--steps", "shoptet", "--weights-file", "w", "--abra-codes-file", "a"], {}),
                          (["--steps", "shoptet"], {so.ENV_TOKEN: TOKEN})):
            with contextlib.redirect_stdout(io.StringIO()):
                self.assertEqual(1, run_local.main(argv, env=env, shoptet_main=lambda a: self.fail("must not run")))

    def test_all_does_not_include_shoptet(self):
        calls = []
        with contextlib.redirect_stdout(io.StringIO()):
            run_local.main([], env={refresh.ENV_SOURCE: "Host=h;Database=Heblo_V3", refresh.ENV_TARGET: "Host=h;Database=Heblo_TST"},
                           refresh_main=lambda a: 0, fixtures_main=lambda a: 0,
                           shoptet_main=lambda a: calls.append(a) or 0)
        self.assertEqual([], calls)


if __name__ == "__main__":
    unittest.main()
