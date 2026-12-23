#!/usr/bin/env python3
"""Staging mock orders: generate a batch of fictitious orders in the Shoptet TEST store 780175 (issue #4740).

Staging reads sales from the Shoptet test store, which has few and old orders, so sales/consumption charts in
Heblo staging are empty. This step replaces a marked batch of mock orders spread over the last N days.

Safety rules (enforced before any write):
  * dry run is the default; a real run needs --write (and Ondra's approval, see docs/development/staging-data-refresh.md);
  * the store is checked with GET /api/eshop: eshopId must be exactly 780175, otherwise the run stops
    (production anela.cz is projectId 269953 and is never touched). The API host is fixed in this file;
  * only orders created by an earlier batch are deleted: e-mail mock+<n>@example.com AND the marker in notes.eshopRemark (read from the order detail, the list does not return it);
  * the token is read from SHOPTET_TEST_API_TOKEN, never printed, logged or passed as an argument;
  * output is counts and codes of products only; no customer data (all customers are invented anyway).

Inputs (files, no production data beyond quantities per product code):
  --weights-file  CSV `code,quantity`: quantities per product code sold in production over the last 100 days.
  --abra-codes-file  product codes that exist in the Abra test company (CSV with a `code` column or one code per line).
"""
import argparse
import csv
import json
import os
import random
import re
import sys
import time
import unicodedata
import urllib.error
import urllib.parse
import urllib.request
from datetime import datetime, timedelta, timezone
from pathlib import Path

HERE = Path(__file__).resolve().parent
sys.path.insert(0, str(HERE))
import refresh  # noqa: E402

TEST_STORE_ID = 780175
BASE_URL = "https://api.myshoptet.com"
ENV_TOKEN = "SHOPTET_TEST_API_TOKEN"
MARKER = "MOCK-STAGING-REFRESH"
EXTERNAL_PREFIX = "MOCK-STG-"
EMAIL_RE = re.compile(r"^mock\+\d+@example\.com$")
STATUS_MIX = (("completed", 80), ("processing", 8), ("new", 6), ("cancelled", 6))  # percent
STATUS_NAMES = {"completed": ("vyrizena",), "processing": ("vyrizuje se",), "new": ("nova", "prijata"),
                "cancelled": ("stornovana", "storno")}
STATUS_IDS = {"cancelled": -4, "processing": -2}  # documented system ids (docs/integrations/shoptet-api.md 3.2, 3.4)
DEFAULT_DAYS, DEFAULT_PER_DAY = 100, 20
REQUESTS_PER_SECOND = 3  # the token is shared with Heblo; see docs/integrations/shoptet-api.md 3.14


class ShoptetError(refresh.RefreshError):
    pass


class Client:
    """Minimal Shoptet REST client: fixed host, throttled, retries 429 only. Never logs headers or bodies."""

    def __init__(self, token, opener=urllib.request.urlopen, sleep=time.sleep, clock=time.monotonic):
        if not token:
            raise ShoptetError(f"environment variable not set or empty: {ENV_TOKEN}")
        self._token, self._open, self._sleep, self._clock = token, opener, sleep, clock
        self._last = 0.0

    def request(self, method, path, params=None, body=None):
        url = BASE_URL + path
        if params:
            url += "?" + "&".join(f"{k}={urllib.parse.quote(str(v), safe='')}" for k, v in params.items())
        data = json.dumps(body).encode() if body is not None else None
        for attempt in range(4):
            wait = self._last + 1.0 / REQUESTS_PER_SECOND - self._clock()
            if wait > 0:
                self._sleep(wait)
            self._last = self._clock()
            req = urllib.request.Request(url, data=data, method=method, headers={
                "Shoptet-Private-API-Token": self._token, "Content-Type": "application/json"})
            try:
                with self._open(req, timeout=60) as resp:
                    raw = resp.read()
                    return json.loads(raw) if raw else {}
            except urllib.error.HTTPError as e:
                if e.code == 429 and attempt < 3:
                    self._sleep(2 ** attempt)
                    continue
                raise ShoptetError(f"Shoptet {method} {path.split('?')[0]} failed with HTTP {e.code}") from None
            except (urllib.error.URLError, OSError, ValueError):
                raise ShoptetError(f"Shoptet {method} {path.split('?')[0]} failed (details withheld)") from None
        raise ShoptetError(f"Shoptet {method} {path.split('?')[0]} failed")

    def get(self, path, params=None):
        return self.request("GET", path, params)


def assert_test_store(info):
    """Hard guard: the /api/eshop answer must say this is the test store."""
    try:
        store_id = int(info["data"]["contactInformation"]["eshopId"])
    except (KeyError, TypeError, ValueError):
        raise ShoptetError("cannot read the store id from /api/eshop; refusing to continue") from None
    if store_id != TEST_STORE_ID:
        raise ShoptetError(f"token belongs to store {store_id}, not the test store {TEST_STORE_ID}; refusing to continue")
    return store_id


def fold(text):
    return "".join(c for c in unicodedata.normalize("NFD", (text or "").lower()) if not unicodedata.combining(c))


def read_codes(path):
    """Product codes from a CSV with a `code` column, or one code per line."""
    rows = [r for r in csv.reader(Path(path).read_text(encoding="utf-8-sig").splitlines()) if r and r[0].strip()]
    if rows and rows[0][0].strip().lower() == "code":
        header = [h.strip().lower() for h in rows[0]]
        idx = header.index("code")
        return [r[idx].strip() for r in rows[1:] if r[idx].strip()]
    return [r[0].strip() for r in rows]


def read_weights(path):
    out = {}
    for r in csv.DictReader(Path(path).read_text(encoding="utf-8-sig").splitlines()):
        code, qty = (r.get("code") or "").strip(), (r.get("quantity") or "").strip()
        if code and qty:
            try:
                q = float(qty)
            except ValueError:
                raise ShoptetError("weights file: quantity is not a number") from None
            if q > 0:
                out[code] = out.get(code, 0) + q
    if not out:
        raise ShoptetError("weights file has no usable rows (expected columns: code,quantity)")
    return out


def read_variants(client, log=print):
    """Visible, non-set variants of the test store: {code: {name, price, vat}}. One detail call per product."""
    variants, page = {}, 1
    while True:
        data = client.get("/api/products", {"itemsPerPage": 100, "page": page})["data"]
        for p in data.get("products", []):
            detail = client.get(f"/api/products/{p['guid']}")["data"]
            if detail.get("setItems") or detail.get("type") not in (None, "product"):
                continue
            for v in detail.get("variants", []):
                code, price = v.get("code"), v.get("price")
                if code and price and float(price) > 0:
                    variants[code] = {"name": v.get("name") or detail.get("name") or code,
                                      "price": f"{float(price):.2f}", "vat": str(v.get("vatRate") or "21")}
        if page >= int(data.get("paginator", {}).get("pageCount", 1)):
            return variants
        page += 1


def pick_usable(variants, abra_codes, weights):
    """Intersection of the test store and Abra test company; reports skipped codes (those with a weight)."""
    abra = set(abra_codes)
    usable = {c: v for c, v in variants.items() if c in abra}
    weighted = {c: w for c, w in weights.items() if c in usable}
    skipped = sorted(c for c in weights if c not in usable)
    if not weighted:
        raise ShoptetError("no product code is in all of: weights file, test store, Abra test company")
    return usable, weighted, skipped


def resolve_statuses(eshop):
    """{kind: statusId} for the kinds found in the store (by system id or name)."""
    found = {}
    listed = eshop["data"].get("orderStatuses") or []
    ids = {s.get("id") for s in listed}
    for kind, names in STATUS_NAMES.items():
        for s in listed:
            if any(n in fold(s.get("name")) for n in names):
                found[kind] = s["id"]
                break
        else:
            if kind in STATUS_IDS and STATUS_IDS[kind] in ids:
                found[kind] = STATUS_IDS[kind]
    return found


def flatten_methods(value):
    if isinstance(value, dict):
        return [m for group in value.values() for m in flatten_methods(group)]
    return [m for m in (value or []) if isinstance(m, dict) and m.get("guid")]


def resolve_methods(eshop):
    d = eshop["data"]
    payments = flatten_methods(d.get("paymentMethods"))
    shipping = flatten_methods(d.get("shippingMethods"))
    if not payments or not shipping:
        raise ShoptetError("the test store has no payment or shipping methods")
    return payments, shipping


def build_plan(per_day, days, now, rng, statuses, weighted, usable, payments, shipping):
    """The list of order dicts (POST bodies) for the batch; deterministic for a given rng seed."""
    codes, weights = zip(*sorted(weighted.items()))
    kinds = [k for k, _ in STATUS_MIX if k in statuses]
    kind_weights = [w for k, w in STATUS_MIX if k in statuses]
    orders, n = [], 0
    for day in range(days):
        for _ in range(per_day):
            n += 1
            created = (now - timedelta(days=day + 1)).replace(hour=rng.randint(7, 20), minute=rng.randint(0, 59),
                                                              second=rng.randint(0, 59), microsecond=0)
            items = []
            for code in dict.fromkeys(rng.choices(codes, weights=weights, k=rng.randint(1, 5))):
                v = usable[code]
                items.append({"itemType": "product", "code": code, "name": v["name"], "vatRate": v["vat"],
                              "itemPriceWithVat": v["price"], "amount": str(rng.choice((1, 1, 1, 2, 3)))})
            pay, ship = rng.choice(payments), rng.choice(shipping)
            items.append({"itemType": "billing", "name": pay.get("name") or "Platba", "vatRate": "21",
                          "itemPriceWithVat": "0.00", "amount": "1"})
            items.append({"itemType": "shipping", "name": ship.get("name") or "Doprava", "vatRate": "21",
                          "itemPriceWithVat": "0.00", "amount": "1"})
            kind = rng.choices(kinds, weights=kind_weights)[0]
            orders.append({"data": {
                "externalCode": f"{EXTERNAL_PREFIX}{n:06d}",
                "creationTime": created.strftime("%Y-%m-%dT%H:%M:%S+0000"),
                "statusId": statuses[kind],
                "email": f"mock+{n:06d}@example.com",
                "phone": f"+420600{n % 1000000:06d}",
                "paymentMethodGuid": pay["guid"], "shippingGuid": ship["guid"],
                "currency": {"code": "CZK"},
                "billingAddress": {"fullName": f"Test Customer {n:06d}", "street": "Testovaci 1", "city": "Praha",
                                   "zip": "11000"},
                "notes": {"eshopRemark": MARKER},
                "items": items}})
    return orders


def find_previous_batch(client):
    """Codes of orders from an earlier batch: invented e-mail (list) AND the marker in notes.eshopRemark (detail).

    The order list returns only the customer remark, never notes.eshopRemark, so candidates picked by e-mail
    are confirmed with GET /api/orders/{code}?include=notes.
    """
    codes, page = [], 1
    while True:
        data = client.get("/api/orders", {"itemsPerPage": 100, "page": page})["data"]
        for o in data.get("orders", []):
            if not EMAIL_RE.match(o.get("email") or ""):
                continue
            detail = client.get(f"/api/orders/{o['code']}", {"include": "notes"})["data"]["order"]
            if MARKER in ((detail.get("notes") or {}).get("eshopRemark") or ""):
                codes.append(o["code"])
        if page >= int(data.get("paginator", {}).get("pageCount", 1)):
            return codes
        page += 1


def run(client, weights, abra_codes, days, per_day, dry_run, seed=None, now=None, log=print):
    """Plan (dry run) or apply the batch. Returns the number of orders created (0 in a dry run)."""
    assert_test_store(client.get("/api/eshop"))  # first call, before anything else
    log(f"Shoptet store verified (store={TEST_STORE_ID}, dry_run={dry_run}).")
    eshop = client.get("/api/eshop", {"include": "orderStatuses,paymentMethods,shippingMethods"})
    assert_test_store(eshop)
    statuses = resolve_statuses(eshop)
    if "completed" not in statuses:
        raise ShoptetError("no completed order status found in the test store")
    payments, shipping = resolve_methods(eshop)
    usable, weighted, skipped = pick_usable(read_variants(client, log), abra_codes, weights)
    now = now or datetime.now(timezone.utc)
    plan = build_plan(per_day, days, now, random.Random(seed if seed is not None else now.strftime("%Y-%m-%d")),
                      statuses, weighted, usable, payments, shipping)
    previous = find_previous_batch(client)
    log(f"Usable product codes: {len(weighted)}; skipped (weighted but not in test store and Abra): {len(skipped)}")
    if skipped:
        log("Skipped codes: " + ", ".join(skipped))
    log(f"Statuses resolved: {', '.join(sorted(statuses))}; payment methods: {len(payments)}; shipping methods: {len(shipping)}")
    log(f"PLAN delete previous batch: {len(previous)} orders; create: {len(plan)} orders over {days} days")
    if dry_run:
        log("DRY RUN: no write performed.")
        return 0
    for i, code in enumerate(previous, 1):
        client.request("DELETE", f"/api/orders/{code}")
        if i % 100 == 0:
            log(f"Deleted {i}/{len(previous)}")
    created = 0
    for body in plan:
        client.request("POST", "/api/orders", body=body)
        created += 1
        if created % 100 == 0:
            log(f"Created {created}/{len(plan)}")
    log(f"Created {created} orders, deleted {len(previous)}.")
    return created


def verify_backdating(client, log=print):
    """After a write: the oldest mock order must really be older than a day (else back-dating was ignored)."""
    orders = client.get("/api/orders", {"itemsPerPage": 1, "sort": "creationTime"})["data"].get("orders", [])
    log(f"Back-dating check: {'oldest order is older than 1 day' if orders and _age_days(orders[0]) > 1 else 'NOT confirmed'}")


def _age_days(order):
    t = datetime.strptime(order["creationTime"], "%Y-%m-%dT%H:%M:%S%z")
    return (datetime.now(timezone.utc) - t).days


def main(argv=None, client_factory=Client):
    ap = argparse.ArgumentParser()
    ap.add_argument("--dry-run", action="store_true", help="default")
    ap.add_argument("--write", action="store_true", help="really create/delete orders in test store 780175")
    ap.add_argument("--weights-file", required=True, metavar="CSV")
    ap.add_argument("--abra-codes-file", required=True, metavar="FILE")
    ap.add_argument("--days", type=int, default=DEFAULT_DAYS)
    ap.add_argument("--per-day", type=int, default=DEFAULT_PER_DAY)
    ap.add_argument("--seed", default=None, help="random seed (default: today's date, so a same-day re-run is identical)")
    args = ap.parse_args(argv)
    dry_run = not args.write
    try:
        if args.days < 1 or args.per_day < 1:
            raise ShoptetError("--days and --per-day must be at least 1")
        client = client_factory((os.environ.get(ENV_TOKEN) or "").strip())
        weights, abra = read_weights(args.weights_file), read_codes(args.abra_codes_file)
        created = run(client, weights, abra, args.days, args.per_day, dry_run, args.seed)
        if created:
            verify_backdating(client)
    except refresh.RefreshError as e:
        print(f"ERROR: {e}")
        return 1
    except Exception as e:  # never print the message
        print(f"ERROR: unexpected {type(e).__name__} (details withheld)")
        return 1
    print("Done.")
    return 0


if __name__ == "__main__":
    sys.exit(main())
