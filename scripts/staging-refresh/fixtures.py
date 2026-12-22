#!/usr/bin/env python3
"""Staging fixtures: seed fictitious data into Heblo_TST for modules that hold personal data (issue #4739).

Applies the SQL files of ./fixtures (sorted by name) in ONE staging transaction. The files replace the
content of the personal-data tables that the DB copy never fills (meetings, Smartsupp, issued invoices,
classification history, packages, overtime) and add transport boxes for states that are missing after the copy.
Re-running gives the same result (delete + insert with stable ids); dates are relative to the run date.

Reads STAGING_DB_CONNECTION_STRING (Npgsql style) from the environment. Never touches production.
Safety rules (enforced before any write):
  * target database name must be exactly Heblo_TST;
  * dry run opens the session read-only and only reports the plan (files, tables, current row counts);
  * output: file names, table names and row counts only, never row data or connection details.
"""
import argparse
import os
import re
import sys
from pathlib import Path

HERE = Path(__file__).resolve().parent
sys.path.insert(0, str(HERE))
import refresh  # noqa: E402

FIXTURES_DIR = HERE / "fixtures"
CATALOG_NOTE = ("NOTE MAS001001M: the catalog comes from Abra Flexi, not from the database; it cannot be seeded here. "
                "Check it in the staging catalog (see docs/testing/test-data-fixtures.md).")
TOUCHED = re.compile(r'^\s*(?:DELETE\s+FROM|INSERT\s+INTO)\s+"(\w+)"', re.I | re.M)


def fixture_files(directory=FIXTURES_DIR):
    files = sorted(Path(directory).glob("*.sql"))
    if not files:
        raise refresh.RefreshError("no fixture files found")
    return files


def touched_tables(sql):
    """Tables a fixture file deletes from or inserts into, in order of first appearance."""
    seen = []
    for t in TOUCHED.findall(sql):
        if t not in seen:
            seen.append(t)
    return seen


def assert_target(conn):
    db = conn.execute("SELECT current_database()").fetchone()[0]
    if db != refresh.TARGET_DB:
        raise refresh.RefreshError(f"target database is not {refresh.TARGET_DB}; refusing to continue")


def run(conn, dry_run, directory=FIXTURES_DIR, log=print):
    """Apply (or, with dry_run, plan) the fixtures. Returns a list of problems (empty = ok)."""
    assert_target(conn)
    if dry_run:
        ro = conn.execute("SHOW default_transaction_read_only").fetchone()[0]
        if ro != "on":
            raise refresh.RefreshError("dry-run target session is not read-only; refusing to continue")
    log(f"Fixtures target verified (target={refresh.TARGET_DB}, dry_run={dry_run}).")
    files = [(f, f.read_text(encoding="utf-8")) for f in fixture_files(directory)]
    existing = set(refresh.list_tables(conn))
    problems = []
    for f, sql in files:
        for t in touched_tables(sql):
            if t not in existing:
                problems.append(f"{f.name}: table {t} does not exist in staging")
    if problems:
        return problems
    log(CATALOG_NOTE)  # shown in the dry run too, so the operator sees it before the real run
    if dry_run:
        for f, sql in files:
            for t in touched_tables(sql):
                log(f"PLAN {f.name}: replace {t} (current rows={refresh.count(conn, t)})")
        log("DRY RUN: no write performed.")
        return problems

    conn.autocommit = False
    try:
        conn.execute("SET LOCAL TIME ZONE 'UTC'")
        for f, sql in files:
            conn.execute(sql)
            for t in touched_tables(sql):
                log(f"APPLIED {f.name}: {t} rows={refresh.count(conn, t)}")
        log_transport_box_states(conn, log)
        conn.commit()
    except Exception as e:
        conn.rollback()
        raise refresh.RefreshError(f"fixtures failed and were rolled back ({refresh.describe_error(e)})") from None
    finally:
        conn.autocommit = True
    return problems


def log_transport_box_states(conn, log=print):
    rows = conn.execute('SELECT "State", count(*) FROM public."TransportBoxes" GROUP BY 1 ORDER BY 1').fetchall()
    log("VERIFY transport boxes per state: " + ", ".join(f"{s}={n}" for s, n in rows))


def main(argv=None):
    ap = argparse.ArgumentParser()
    ap.add_argument("--dry-run", action="store_true")
    ap.add_argument("--sslrootcert", metavar="PATH", default=os.environ.get(refresh.ENV_SSLROOTCERT),
                    help=f"CA bundle (PEM) used to verify the server; default: {refresh.ENV_SSLROOTCERT} or 'system'")
    args = ap.parse_args(argv)
    try:
        cs = (os.environ.get(refresh.ENV_TARGET) or "").strip()
        if not cs:
            raise refresh.RefreshError(f"environment variable not set or empty: {refresh.ENV_TARGET} "
                                       "(see docs/development/staging-data-refresh.md, section Local run)")
        refresh.resolve_sslrootcert(args.sslrootcert)
        conn = refresh.connect(refresh.parse_connection_string(cs, args.sslrootcert), args.dry_run,
                               "heblo-staging-fixtures", "staging")
        problems = run(conn, args.dry_run)
    except refresh.RefreshError as e:
        print(f"ERROR: {e}")
        return 1
    except Exception as e:  # never print the message (may contain host/user)
        print(f"ERROR: unexpected {type(e).__name__} (details withheld)")
        return 1
    if problems:
        print("FAILED:")
        for p in problems:
            print(f"  - {p}")
        return 1
    print("Done.")
    return 0


if __name__ == "__main__":
    sys.exit(main())
