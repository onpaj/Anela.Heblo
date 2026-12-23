#!/usr/bin/env python3
"""Verification of a staging data refresh (issue #4741). READ-ONLY: it never writes anywhere.

Checks (every one is a row of the Markdown summary; any FAILED row makes the exit code 1):
  1. Row counts of every `copy` table, staging vs production (production is read-only). The difference may be at
     most the allowance (rows created in production / staging while the refresh ran, see --tolerance-*); rows of the
     fixture transport boxes (ids >= 900000, code FXTnnn) are not counted on the staging side.
  2. Fixture presence: every table a fixture file inserts into (files in fixtures/) has rows in staging, and the
     transport boxes cover all five states.
  3. Mock orders in the Shoptet test store 780175 (GET only; skipped when SHOPTET_TEST_API_TOKEN is not set).
  4. Smoke calls against the staging API: /health and read endpoints (catalog, manufacture orders, transport boxes,
     purchase orders) return HTTP 200 with a non-empty list.

The summary holds counts and status only: no row data, no URLs with parameters, no secrets.
Connection strings by name: PROD_DB_READONLY_CONNECTION_STRING, STAGING_DB_CONNECTION_STRING (as in run-local.py).
API access (names only): STAGING_API_BEARER_TOKEN, or E2E_CLIENT_ID + E2E_CLIENT_SECRET + AZURE_TENANT_ID
(client-credentials token, like the E2E tests).
"""
import argparse
import json
import os
import re
import sys
import urllib.error
import urllib.parse
import urllib.request
from pathlib import Path

HERE = Path(__file__).resolve().parent
sys.path.insert(0, str(HERE))
import refresh  # noqa: E402
import fixtures  # noqa: E402
import shoptet_orders  # noqa: E402

DEFAULT_API_URL = "https://heblo.stg.anela.cz"
API_SCOPE = "api://8b34be89-f86f-422f-af40-7dbcd30cb66a/.default"  # same as frontend/test/e2e/helpers/e2e-auth-helper.ts
ENV_API_TOKEN = "STAGING_API_BEARER_TOKEN"
OK, FAILED, SKIPPED = "OK", "FAILED", "SKIPPED"
INSERT_INTO = re.compile(r'^\s*INSERT\s+INTO\s+"(\w+)"', re.I | re.M)
TRANSPORT_STATES = ("New", "Opened", "InTransit", "Received", "Stocked")
# Read endpoints: (label, path). The path is fixed here, never taken from input.
SMOKE_ENDPOINTS = (
    ("catalog list", "/api/catalog?pageNumber=1&pageSize=5"),
    ("manufacture orders", "/api/ManufactureOrder"),
    ("transport boxes", "/api/transport-boxes"),
    ("purchase orders", "/api/purchase-orders"),
)
# Staging-side rows of fixture transport boxes are not production rows (fixtures/06_transport_boxes.sql).
FIXTURE_BOX = '"Id" >= 900000 AND "Code" LIKE \'FXT%\''
STAGING_ONLY_FILTER = {
    "TransportBoxes": FIXTURE_BOX,
    "TransportBoxItems": f'"TransportBoxId" IN (SELECT "Id" FROM public."TransportBoxes" WHERE {FIXTURE_BOX})',
    "TransportBoxStateLogs": f'"TransportBoxId" IN (SELECT "Id" FROM public."TransportBoxes" WHERE {FIXTURE_BOX})',
}


class Result:
    def __init__(self, name, status, detail=""):
        self.name, self.status, self.detail = name, status, detail


def allowed_drift(prod_count, percent, min_rows):
    """Rows by which staging may differ from production: rows created while the run was going."""
    return max(int(min_rows), int(prod_count * percent / 100.0))


def compare_counts(prod, stg, percent, min_rows):
    """prod, stg: {table: count} (staging without fixture rows). One Result per table."""
    out = []
    for table in sorted(prod):
        p, s = prod[table], stg.get(table)
        if s is None:
            out.append(Result(f"rows {table}", FAILED, f"production {p}, staging missing"))
            continue
        allowed = allowed_drift(p, percent, min_rows)
        diff = abs(p - s)
        out.append(Result(f"rows {table}", OK if diff <= allowed else FAILED,
                          f"production {p}, staging {s}, difference {diff}, allowed {allowed}"))
    return out


def copy_tables(classification):
    return sorted(t for t in classification["copy"] if not t.endswith("*"))


def count_tables(conn, tables, staging_side):
    counts = {}
    for t in tables:
        sql = f"SELECT count(*) FROM {refresh.SCHEMA}.{refresh.q(t)}"
        if staging_side and t in STAGING_ONLY_FILTER:
            sql += f" WHERE NOT ({STAGING_ONLY_FILTER[t]})"
        counts[t] = conn.execute(sql).fetchone()[0]
    return counts


def row_count_checks(src, dst, classification, percent, min_rows):
    tables = copy_tables(classification)
    existing_src, existing_dst = set(refresh.list_tables(src)), set(refresh.list_tables(dst))
    out, present = [], []
    for t in tables:
        if t in existing_src and t in existing_dst:
            present.append(t)
        else:
            out.append(Result(f"rows {t}", FAILED, "table missing in " + ("production" if t not in existing_src else "staging")))
    return out + compare_counts(count_tables(src, present, False), count_tables(dst, present, True), percent, min_rows)


def fixture_tables(directory=fixtures.FIXTURES_DIR):
    """Tables the fixture files insert into, minus the copy tables they only top up (transport boxes)."""
    result = {}
    for f in fixtures.fixture_files(directory):
        for t in INSERT_INTO.findall(f.read_text(encoding="utf-8")):
            result.setdefault(t, f.name)
    return result


def fixture_checks(dst, classification, directory=fixtures.FIXTURES_DIR):
    out = []
    copy = set(classification["copy"])
    for table, filename in sorted(fixture_tables(directory).items()):
        if table in copy:
            continue  # topped-up copy tables are checked below / by the row counts
        n = refresh.count(dst, table)
        out.append(Result(f"fixture {table}", OK if n > 0 else FAILED, f"{n} rows ({filename})"))
    if "TransportBoxes" in copy:
        rows = dst.execute(f'SELECT "State", count(*) FROM {refresh.SCHEMA}."TransportBoxes" GROUP BY "State"').fetchall()
        have = {r[0] for r in rows}
        missing = [s for s in TRANSPORT_STATES if s not in have]
        out.append(Result("fixture transport box states", FAILED if missing else OK,
                          f"missing states: {', '.join(missing)}" if missing else f"all {len(TRANSPORT_STATES)} states present"))
    return out


def mock_order_check(client_factory=shoptet_orders.Client):
    token = (os.environ.get(shoptet_orders.ENV_TOKEN) or "").strip()
    if not token:
        return Result("Shoptet mock orders", SKIPPED, f"{shoptet_orders.ENV_TOKEN} not set")
    try:
        client = client_factory(token)
        shoptet_orders.assert_test_store(client.get("/api/eshop"))
        n = len(shoptet_orders.find_previous_batch(client))
    except refresh.RefreshError as e:
        return Result("Shoptet mock orders", FAILED, str(e))
    except Exception as e:  # never print the message
        return Result("Shoptet mock orders", FAILED, f"unexpected {type(e).__name__} (details withheld)")
    return Result("Shoptet mock orders", OK if n > 0 else FAILED, f"{n} mock orders in test store {shoptet_orders.TEST_STORE_ID}")


# ------------------------------------------------------------------ API smoke calls
def fetch_token(env, opener=urllib.request.urlopen):
    token = (env.get(ENV_API_TOKEN) or "").strip()
    if token:
        return token
    cid, secret, tenant = [(env.get(k) or "").strip() for k in ("E2E_CLIENT_ID", "E2E_CLIENT_SECRET", "AZURE_TENANT_ID")]
    if not (cid and secret and tenant):
        raise refresh.RefreshError(f"no API credentials: set {ENV_API_TOKEN}, or E2E_CLIENT_ID, E2E_CLIENT_SECRET and AZURE_TENANT_ID")
    body = urllib.parse.urlencode({"grant_type": "client_credentials", "client_id": cid, "client_secret": secret,
                                   "scope": API_SCOPE}).encode()
    req = urllib.request.Request(f"https://login.microsoftonline.com/{urllib.parse.quote(tenant, safe='')}/oauth2/v2.0/token",
                                 data=body, method="POST", headers={"Content-Type": "application/x-www-form-urlencoded"})
    try:
        with opener(req, timeout=30) as resp:
            return json.loads(resp.read())["access_token"]
    except Exception:
        raise refresh.RefreshError("cannot get an API token (details withheld)") from None


def has_data(payload):
    """True when a JSON answer carries a non-empty list (top level, or the first list property),
    or a positive totalCount."""
    if isinstance(payload, list):
        return len(payload) > 0
    if isinstance(payload, dict):
        for k, v in payload.items():
            if k.lower() == "totalcount" and isinstance(v, int) and v > 0:
                return True
        return any(isinstance(v, list) and len(v) > 0 for v in payload.values())
    return False


def http_get(base, path, token, opener=urllib.request.urlopen):
    """(status, parsed JSON or None). Network errors raise nothing: status 0."""
    headers = {"Accept": "application/json"}
    if token:
        headers["Authorization"] = f"Bearer {token}"
    req = urllib.request.Request(base.rstrip("/") + path, headers=headers, method="GET")
    try:
        with opener(req, timeout=60) as resp:
            raw = resp.read()
            try:
                return resp.status, (json.loads(raw) if raw else None)
            except ValueError:
                return resp.status, None
    except urllib.error.HTTPError as e:
        return e.code, None
    except (urllib.error.URLError, OSError):
        return 0, None


def smoke_checks(base, env, opener=urllib.request.urlopen):
    out = []
    status, _ = http_get(base, "/health", None, opener)
    out.append(Result("API /health", OK if status == 200 else FAILED, f"HTTP {status}"))
    try:
        token = fetch_token(env, opener)
    except refresh.RefreshError as e:
        return out + [Result(f"API {label}", FAILED, str(e)) for label, _ in SMOKE_ENDPOINTS]
    for label, path in SMOKE_ENDPOINTS:
        status, payload = http_get(base, path, token, opener)
        if status != 200:
            out.append(Result(f"API {label}", FAILED, f"HTTP {status}"))
        else:
            out.append(Result(f"API {label}", OK if has_data(payload) else FAILED,
                              "HTTP 200, data present" if has_data(payload) else "HTTP 200, but empty"))
    return out


# ------------------------------------------------------------------ summary
def render_summary(results):
    failed = [r for r in results if r.status == FAILED]
    lines = ["## Staging refresh verification", "",
             f"Result: **{'FAILED' if failed else 'OK'}** ({len(failed)} failed, "
             f"{sum(r.status == SKIPPED for r in results)} skipped, {sum(r.status == OK for r in results)} ok)", "",
             "| Check | Status | Detail |", "|---|---|---|"]
    for r in results:
        lines.append(f"| {r.name} | {r.status} | {r.detail} |")
    return "\n".join(lines) + "\n"


def run(classification, src, dst, api_url, env, percent, min_rows, client_factory=shoptet_orders.Client,
        opener=urllib.request.urlopen, fixtures_dir=fixtures.FIXTURES_DIR):
    refresh.assert_safety(src, dst, True)  # both sessions read-only, databases Heblo_V3 / Heblo_TST
    results = row_count_checks(src, dst, classification, percent, min_rows)
    results += fixture_checks(dst, classification, fixtures_dir)
    results.append(mock_order_check(client_factory))
    results += smoke_checks(api_url, env, opener)
    return results


def main(argv=None):
    ap = argparse.ArgumentParser(description="Read-only verification of a staging data refresh.")
    ap.add_argument("--tables", default=str(HERE / "tables.yml"))
    ap.add_argument("--api-url", default=DEFAULT_API_URL, help="staging API base URL (default: %(default)s)")
    ap.add_argument("--tolerance-percent", type=float, default=0.5,
                    help="allowed row-count difference per table, percent of production (default 0.5)")
    ap.add_argument("--tolerance-min-rows", type=int, default=25, help="allowed difference is at least this many rows")
    ap.add_argument("--summary-file", metavar="PATH", help="also write the Markdown summary to this file")
    ap.add_argument("--sslrootcert", metavar="PATH", default=os.environ.get(refresh.ENV_SSLROOTCERT))
    args = ap.parse_args(argv)
    try:
        classification = refresh.load_classification(args.tables)
        src_cs, dst_cs = refresh.read_connection_strings(os.environ)
        refresh.resolve_sslrootcert(args.sslrootcert)
        src = refresh.connect(refresh.parse_connection_string(src_cs, args.sslrootcert), True, "heblo-staging-verify-src", "production")
        dst = refresh.connect(refresh.parse_connection_string(dst_cs, args.sslrootcert), True, "heblo-staging-verify-dst", "staging")
        results = run(classification, src, dst, args.api_url, os.environ, args.tolerance_percent, args.tolerance_min_rows)
    except refresh.RefreshError as e:
        print(f"ERROR: {e}")
        return 1
    except Exception as e:  # connection errors etc.: never print the message
        print(f"ERROR: unexpected {type(e).__name__} (details withheld)")
        return 1
    summary = render_summary(results)
    print(summary)
    if args.summary_file:
        Path(args.summary_file).write_text(summary, encoding="utf-8")
    return 1 if any(r.status == FAILED for r in results) else 0


if __name__ == "__main__":
    sys.exit(main())
