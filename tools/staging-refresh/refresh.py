#!/usr/bin/env python3
"""Staging data refresh: copy `copy` tables from production (read-only) to Heblo_TST.

Issue #4738. Reads connection strings (Npgsql style) from the environment:
  PROD_DB_READONLY_CONNECTION_STRING   source, read-only role
  STAGING_DB_CONNECTION_STRING         target (must be database Heblo_TST)

Safety rules (enforced here, before any write):
  * every table in schema `public` of BOTH databases must be classified in tables.yml,
    otherwise the run fails with nothing written;
  * target database name must be exactly Heblo_TST, source must not be;
  * source session must be read-only (default_transaction_read_only=on);
  * dry-run opens the target read-only, so it cannot write at all.
Output: table names, counts and column names only. Never row data, never connection details.
"""
import argparse
import os
import sys
from collections import defaultdict
from pathlib import Path

TARGET_DB = "Heblo_TST"
SOURCE_DB = "Heblo_V3"
GROUPS = ("copy", "personal", "staging_owned", "ignore")
SCHEMA = "public"


class RefreshError(Exception):
    """Expected failure; message must contain no secrets or row data."""


# ---------------------------------------------------------------- pure helpers
def parse_connection_string(cs):
    """Npgsql-style 'Host=..;Port=..;Database=..;Username=..;Password=..' -> psycopg kwargs."""
    aliases = {
        "host": "host", "server": "host", "port": "port",
        "database": "dbname", "db": "dbname",
        "username": "user", "user id": "user", "userid": "user", "user": "user",
        "password": "password", "pwd": "password",
        "ssl mode": "sslmode", "sslmode": "sslmode",
    }
    out = {}
    for part in cs.strip().split(";"):
        if "=" not in part:
            continue
        key, value = part.split("=", 1)
        key = key.strip().lower()
        if key in aliases:
            out[aliases[key]] = value.strip()
    if "sslmode" in out:
        out["sslmode"] = {"require": "require", "disable": "disable", "prefer": "prefer"}.get(
            out["sslmode"].lower(), "require")
    missing = [k for k in ("host", "dbname", "user") if k not in out]
    if missing:
        raise RefreshError("connection string is missing: " + ", ".join(missing))
    return out


def load_classification(path):
    import yaml
    with open(path, encoding="utf-8") as f:
        data = yaml.safe_load(f)
    result = {g: list(data.get(g) or []) for g in GROUPS}
    seen = {}
    for group, names in result.items():
        for n in names:
            if n in seen:
                raise RefreshError(f"table {n} is in two groups: {seen[n]} and {group}")
            seen[n] = group
    return result


def classify(table, classification):
    """Return the group of a table, or None if unknown."""
    for group, names in classification.items():
        for n in names:
            if n == table or (n.endswith("*") and table.startswith(n[:-1])):
                return group
    return None


def find_unclassified(tables, classification):
    return sorted(t for t in set(tables) if classify(t, classification) is None)


def toposort(tables, deps):
    """Order so that referenced tables come first. deps: {table: set(referenced tables)}."""
    remaining = {t: (set(deps.get(t, ())) & set(tables)) - {t} for t in tables}
    ordered = []
    while remaining:
        ready = sorted(t for t, d in remaining.items() if not d)
        if not ready:
            raise RefreshError("foreign-key cycle among copy tables: " + ", ".join(sorted(remaining)))
        for t in ready:
            ordered.append(t)
            del remaining[t]
        for d in remaining.values():
            d.difference_update(ready)
    return ordered


def plan_table(table, src_cols, dst_cols):
    """src_cols/dst_cols: {column: (udt_name, is_nullable_no_default_required)}.

    dst_cols value: (udt_name, required) where required = NOT NULL and no default.
    src_cols value: (udt_name,).
    Returns (columns_to_copy, problems, only_src, only_dst).
    """
    common = [c for c in dst_cols if c in src_cols]
    only_src = sorted(c for c in src_cols if c not in dst_cols)
    only_dst = sorted(c for c in dst_cols if c not in src_cols)
    problems = []
    for c in common:
        if src_cols[c][0] != dst_cols[c][0]:
            problems.append(f"type mismatch on column {c}")
    for c in only_dst:
        if dst_cols[c][1]:
            problems.append(f"column {c} exists only in staging and is NOT NULL without default")
    return common, problems, only_src, only_dst


def q(ident):
    return '"' + ident.replace('"', '""') + '"'


# ------------------------------------------------------------------ DB access
def connect(kwargs, read_only, application):
    import psycopg
    conn = psycopg.connect(**kwargs, application_name=application, autocommit=True,
                           connect_timeout=30)
    if read_only:
        conn.execute("SET default_transaction_read_only = on")
    return conn


def list_tables(conn):
    rows = conn.execute(
        "SELECT table_name FROM information_schema.tables "
        "WHERE table_schema = %s AND table_type = 'BASE TABLE' ORDER BY 1", (SCHEMA,)).fetchall()
    return [r[0] for r in rows]


def columns(conn, table):
    rows = conn.execute(
        "SELECT column_name, udt_name, (is_nullable = 'NO' AND column_default IS NULL "
        "AND is_identity = 'NO' AND is_generated = 'NEVER') AS required "
        "FROM information_schema.columns WHERE table_schema = %s AND table_name = %s "
        "ORDER BY ordinal_position", (SCHEMA, table)).fetchall()
    return {r[0]: (r[1], r[2]) for r in rows}


def fk_edges(conn):
    """[(child_table, parent_table)] for all FKs inside schema public."""
    return conn.execute(
        "SELECT c.relname, p.relname FROM pg_constraint k "
        "JOIN pg_class c ON c.oid = k.conrelid JOIN pg_class p ON p.oid = k.confrelid "
        "JOIN pg_namespace n ON n.oid = c.relnamespace JOIN pg_namespace pn ON pn.oid = p.relnamespace "
        "WHERE k.contype = 'f' AND n.nspname = %s AND pn.nspname = %s", (SCHEMA, SCHEMA)).fetchall()


def count(conn, table):
    return conn.execute(f"SELECT count(*) FROM {SCHEMA}.{q(table)}").fetchone()[0]


def table_hash(conn, table):
    return conn.execute(
        f"SELECT md5(coalesce(string_agg(md5(t::text), '' ORDER BY md5(t::text)), '')) "
        f"FROM {SCHEMA}.{q(table)} t").fetchone()[0]


def assert_safety(src, dst, dry_run):
    db = dst.execute("SELECT current_database()").fetchone()[0]
    if db != TARGET_DB:
        raise RefreshError(f"target database is not {TARGET_DB}; refusing to continue")
    sdb = src.execute("SELECT current_database()").fetchone()[0]
    if sdb == TARGET_DB:
        raise RefreshError("source and target are the same database; refusing to continue")
    if sdb != SOURCE_DB:
        raise RefreshError(f"source database is not {SOURCE_DB}; refusing to continue")
    ro = src.execute("SHOW default_transaction_read_only").fetchone()[0]
    if ro != "on":
        raise RefreshError("source session is not read-only; refusing to continue")
    if dry_run:
        tro = dst.execute("SHOW default_transaction_read_only").fetchone()[0]
        if tro != "on":
            raise RefreshError("dry-run target session is not read-only; refusing to continue")


# ----------------------------------------------------------------------- main
def run(classification, src, dst, dry_run, log=print):
    failures = []
    assert_safety(src, dst, dry_run)
    log(f"Source and target verified (target={TARGET_DB}, source read-only, dry_run={dry_run}).")

    # Guard 1: classification covers both databases.
    src_tables, dst_tables = list_tables(src), list_tables(dst)
    unknown = find_unclassified(src_tables + dst_tables, classification)
    if unknown:
        raise RefreshError("tables missing from tables.yml (nothing was written): " + ", ".join(unknown))
    log(f"Classification covers all tables (prod={len(src_tables)}, staging={len(dst_tables)}).")

    # Plan.
    copy = [t for t in classification["copy"]]
    plan, skipped = {}, []
    for t in copy:
        if t not in src_tables or t not in dst_tables:
            where = "production" if t not in src_tables else "staging"
            skipped.append(t)
            failures.append(f"{t}: copy table missing in {where}")
            continue
        cols, problems, only_src, only_dst = plan_table(t, columns(src, t), columns(dst, t))
        if problems:
            skipped.append(t)
            failures.extend(f"{t}: {p}" for p in problems)
            continue
        plan[t] = cols
        diff = ""
        if only_src or only_dst:
            diff = f" (prod-only columns: {','.join(only_src) or '-'}; staging-only columns: {','.join(only_dst) or '-'})"
        log(f"PLAN {t}: prod rows={count(src, t)}, columns={len(cols)}{diff}")
    for t in skipped:
        log(f"SKIP {t}")

    # FK structure on staging.
    edges = fk_edges(dst)
    deps = defaultdict(set)
    for child, parent in edges:
        deps[child].add(parent)
    order = toposort(list(plan), deps)
    for child, parent in edges:  # FK from a non-copy table into a copy table would block TRUNCATE
        if parent in plan and child not in plan and classify(child, classification) != "copy":
            raise RefreshError(f"table {child} references copy table {parent}; classify or resolve before running")
    for child, parent in edges:
        if child in plan and parent not in plan and parent != child:
            log(f"NOTE {child} -> {parent}: reference into a non-copied table (values kept as is)")

    protected = [t for g in ("staging_owned", "personal") for t in dst_tables
                 if classify(t, classification) == g]
    before = {t: (count(dst, t), table_hash(dst, t) if classify(t, classification) == "staging_owned" else None)
              for t in protected}

    if dry_run:
        log("DRY RUN: no write performed.")
        return failures
    if not order:
        log("Nothing to copy.")
        return failures

    # Copy in one staging transaction; any error rolls everything back.
    snapshot_counts = {}
    import psycopg
    src.autocommit = False
    src.isolation_level = psycopg.IsolationLevel.REPEATABLE_READ
    src.read_only = True
    dst.autocommit = False
    try:
        for t in order:
            snapshot_counts[t] = count(src, t)
        dst.execute("TRUNCATE " + ", ".join(f"{SCHEMA}.{q(t)}" for t in order) + " RESTART IDENTITY")
        for t in order:
            cl = ", ".join(q(c) for c in plan[t])
            with src.cursor().copy(f"COPY {SCHEMA}.{q(t)} ({cl}) TO STDOUT (FORMAT BINARY)") as out, \
                    dst.cursor().copy(f"COPY {SCHEMA}.{q(t)} ({cl}) FROM STDIN (FORMAT BINARY)") as inp:
                for block in out:
                    inp.write(block)
            for (col,) in dst.execute(
                    "SELECT a.attname FROM pg_attribute a WHERE a.attrelid = %s::regclass AND a.attnum > 0 "
                    "AND NOT a.attisdropped AND pg_get_serial_sequence(%s, a.attname) IS NOT NULL",
                    (f"{SCHEMA}.{q(t)}", f"{SCHEMA}.{q(t)}")).fetchall():
                dst.execute(
                    f"SELECT setval(pg_get_serial_sequence(%s, %s), coalesce(max({q(col)}), 1), "
                    f"max({q(col)}) IS NOT NULL) FROM {SCHEMA}.{q(t)}", (f"{SCHEMA}.{q(t)}", col))
            log(f"COPIED {t}: rows={count(dst, t)}")
        dst.commit()
    except Exception as e:
        dst.rollback()
        sqlstate = getattr(e, "sqlstate", None)
        constraint = getattr(getattr(e, "diag", None), "constraint_name", None)
        raise RefreshError(f"copy failed and was rolled back ({type(e).__name__}"
                           f"{', sqlstate ' + sqlstate if sqlstate else ''}"
                           f"{', constraint ' + constraint if constraint else ''})") from None
    finally:
        src.rollback()
        dst.autocommit = True
        src.autocommit = True

    # Verify.
    for t in order:
        n_dst, n_src = count(dst, t), snapshot_counts[t]
        ok = "OK" if n_dst == n_src else "MISMATCH"
        log(f"VERIFY {t}: staging={n_dst} prod_snapshot={n_src} {ok}")
        if n_dst != n_src:
            failures.append(f"{t}: row count mismatch after copy")
    for t, (c, h) in before.items():
        c2 = count(dst, t)
        h2 = table_hash(dst, t) if h is not None else None
        if c != c2 or h != h2:
            failures.append(f"{t}: protected table changed")
    log(f"VERIFY protected tables unchanged: {len(before)} checked.")
    return failures


def main(argv=None):
    ap = argparse.ArgumentParser()
    ap.add_argument("--tables", default=str(Path(__file__).with_name("tables.yml")))
    ap.add_argument("--dry-run", action="store_true")
    args = ap.parse_args(argv)
    try:
        classification = load_classification(args.tables)
        src_cs = os.environ.get("PROD_DB_READONLY_CONNECTION_STRING")
        dst_cs = os.environ.get("STAGING_DB_CONNECTION_STRING")
        if not src_cs or not dst_cs:
            raise RefreshError("PROD_DB_READONLY_CONNECTION_STRING and STAGING_DB_CONNECTION_STRING must be set")
        src = connect(parse_connection_string(src_cs), True, "heblo-staging-refresh-src")
        dst = connect(parse_connection_string(dst_cs), args.dry_run, "heblo-staging-refresh-dst")
        failures = run(classification, src, dst, args.dry_run)
    except RefreshError as e:
        print(f"ERROR: {e}")
        return 1
    except Exception as e:  # connection errors etc.: never print the message (may contain host/user)
        print(f"ERROR: unexpected {type(e).__name__} (details withheld)")
        return 1
    if failures:
        print("FAILED:")
        for f in failures:
            print(f"  - {f}")
        return 1
    print("Done.")
    return 0


if __name__ == "__main__":
    sys.exit(main())
