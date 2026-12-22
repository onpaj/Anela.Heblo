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
  * a `personal` table with an FK into a copy table is truncated with it (never copied, never read
    from production); such an FK from any other non-copy table fails the run;
  * dry-run opens the target read-only, so it cannot write at all.
Output: table names, counts and column names only. Never row data, never connection details.
"""
import argparse
import os
import re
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
def resolve_sslrootcert(value=None):
    """CA bundle for server verification: 'system' (OS trust store, default) or the path of an
    existing PEM file (PGSSLROOTCERT / --sslrootcert). Verification is never skipped."""
    value = (value or "").strip()
    if not value or value == "system":
        return "system"
    if not os.path.isfile(value):
        raise RefreshError("sslrootcert file not found (check PGSSLROOTCERT / --sslrootcert; "
                           "see docs/development/staging-data-refresh.md, section TLS root CA)")
    return value


def parse_connection_string(cs, sslrootcert=None):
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
    out["sslmode"] = resolve_sslmode(out.get("sslmode"))
    out["sslrootcert"] = resolve_sslrootcert(sslrootcert)  # never skips verification
    missing = [k for k in ("host", "dbname", "user") if k not in out]
    if missing:
        raise RefreshError("connection string is missing: " + ", ".join(missing))
    return out


def resolve_sslmode(value):
    """TLS is mandatory and always verified: default verify-full, verify modes pass through,
    `require` (encrypt without verifying) is upgraded to verify-full, anything that may fall
    back to plaintext is rejected."""
    if value is None or not value.strip():
        return "verify-full"
    key = value.strip().lower().replace("-", "").replace("_", "").replace(" ", "")
    if key in ("verifyfull", "require"):
        return "verify-full"
    if key == "verifyca":
        return "verify-ca"
    raise RefreshError("SSL Mode must be verify-full or verify-ca (plaintext fallback is not allowed)")


def load_classification(path):
    import yaml
    with open(path, encoding="utf-8") as f:
        data = yaml.safe_load(f)
    result = {}
    rules = {}
    for g in GROUPS:
        names = []
        for entry in data.get(g) or []:
            if isinstance(entry, dict):
                if g != "copy":
                    raise RefreshError(f"only copy entries may be mappings ({entry.get('table')})")
                names.append(entry["table"])
                rules[entry["table"]] = {"mask": set(entry.get("mask") or []),
                                         "reviewed": set(entry.get("reviewed") or [])}
            else:
                names.append(entry)
        result[g] = names
    result["rules"] = rules
    seen = {}
    for group in GROUPS:
        for n in result[group]:
            if n in seen:
                raise RefreshError(f"table {n} is in two groups: {seen[n]} and {group}")
            seen[n] = group
    return result


def classify(table, classification):
    """Return the group of a table, or None if unknown."""
    for group in GROUPS:
        for n in classification[group]:
            if n == table or (n.endswith("*") and table.startswith(n[:-1])):
                return group
    return None


def find_unclassified(tables, classification):
    return sorted(t for t in set(tables) if classify(t, classification) is None)


def describe_sides(table, src_tables, dst_tables):
    """'Name (prod)', 'Name (staging)' or 'Name (prod, staging)': where the table was found."""
    sides = [n for n, ts in (("prod", src_tables), ("staging", dst_tables)) if table in ts]
    return f"{table} ({', '.join(sides)})"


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


PERSON_LIKE = re.compile(
    r"(by|user|person|email|note|text|description|comment|error|remark|content|summary|subject"
    r"|creator|modifier|owner|author|assignee|employee|worker|operator"
    r"|title|oldvalue|newvalue|extraproperties|pattern)|name$", re.I)
TEXT_TYPES = ("text", "varchar", "bpchar")


def unreviewed_columns(columns_, rule):
    """Columns that look personal / free-text but are neither masked nor reviewed."""
    rule = rule or {"mask": set(), "reviewed": set()}
    return sorted(c for c in columns_
                  if PERSON_LIKE.search(c) and c not in rule["mask"] and c not in rule["reviewed"])


def plan_table(table, src_cols, dst_cols, rule=None):
    """src_cols/dst_cols: {column: (udt_name, is_nullable_no_default_required)}.

    dst_cols value: (udt_name, required) where required = NOT NULL and no default.
    src_cols value: (udt_name,).
    Returns (columns_to_copy, problems, only_src, only_dst).
    Masked columns stay in columns_to_copy (the SELECT replaces them, see select_list).
    """
    rule = rule or {"mask": set(), "reviewed": set()}
    common = [c for c in dst_cols if c in src_cols]
    only_src = sorted(c for c in src_cols if c not in dst_cols)
    only_dst = sorted(c for c in dst_cols if c not in src_cols)
    problems = []
    for c in common:
        if src_cols[c][0] != dst_cols[c][0]:
            problems.append(f"type mismatch on column {c}")
    for c in unreviewed_columns(common, rule):
        problems.append(f"column {c} looks personal/free-text but is neither masked nor reviewed in tables.yml")
    for c in common:
        if c in rule["mask"]:
            not_null = len(dst_cols[c]) > 2 and dst_cols[c][2]
            if not_null and dst_cols[c][0] not in TEXT_TYPES:
                problems.append(f"masked column {c} is NOT NULL and not text; cannot mask")
    for c in only_dst:
        if dst_cols[c][1]:
            problems.append(f"column {c} exists only in staging and is NOT NULL without default")
    return common, problems, only_src, only_dst


def select_list(cols, rule, dst_cols):
    """SELECT expressions: masked columns are never read from the source."""
    mask = (rule or {}).get("mask", set())
    out = []
    for c in cols:
        if c in mask:
            udt = dst_cols[c][0]
            value = "''" if (len(dst_cols[c]) > 2 and dst_cols[c][2]) else "NULL"
            out.append(f"{value}::{q(udt)} AS {q(c)}")
        else:
            out.append(q(c))
    return ", ".join(out)


def split_fk_into_copy(edges, plan, classification):
    """FKs from non-copy tables into planned copy tables (they would block TRUNCATE).

    Returns ({personal_table: sorted parent copy tables}, [(child, parent)] that must fail).
    A `personal` table is truncated with its parents (never copied); staging_owned, ignore and
    unclassified tables, or any non-copy table referencing a truncated personal table, must fail the run because truncating them would destroy staging's own data."""
    personal, blockers = defaultdict(set), []
    for child, parent in edges:
        if parent in plan and child not in plan and classify(child, classification) != "copy":
            if classify(child, classification) == "personal":
                personal[child].add(parent)
            else:
                blockers.append((child, parent))
    # A table that references a truncated personal table would block the TRUNCATE (no CASCADE).
    for child, parent in edges:
        if parent in personal and child not in plan and child not in personal:
            blockers.append((child, parent))
    return {t: sorted(p) for t, p in personal.items()}, blockers


def describe_blockers(blockers, truncate_only):
    """One line per blocker; the wording depends on whether the parent is a copy table or a
    `personal` table that is only being truncated."""
    lines = []
    for child, parent in blockers:
        kind = "truncated personal table" if parent in truncate_only else "copy table"
        lines.append(f"table {child} references {kind} {parent}; classify or resolve before running")
    return "; ".join(lines)


def q(ident):
    return '"' + ident.replace('"', '""') + '"'


# ------------------------------------------------------------------ DB access
def describe_error(e):
    """Safe description of a DB exception: class name and SQLSTATE only, never the message
    (which may contain host, user or database name)."""
    code = getattr(e, "sqlstate", None)
    code = code if isinstance(code, str) and re.fullmatch(r"[0-9A-Z]{5}", code) else "n/a"
    return f"{type(e).__name__}, SQLSTATE {code}"


def connect(kwargs, read_only, application, side="database"):
    """side: 'production' or 'staging'; used only to label connection failures."""
    import psycopg
    try:
        conn = psycopg.connect(**kwargs, application_name=application, autocommit=True,
                               connect_timeout=30)
        if read_only:
            conn.execute("SET default_transaction_read_only = on")
        else:
            # Fail fast (and roll back) instead of waiting on a lock held by the live staging app.
            conn.execute("SET lock_timeout = '60s'")
            conn.execute("SET statement_timeout = '30min'")
    except Exception as e:
        raise RefreshError(f"cannot connect to {side} database ({describe_error(e)}; details withheld)") from None
    return conn


def list_tables(conn):
    # pg_class, not information_schema: the latter shows only tables the role has privileges on,
    # which would hide every non-copy production table from the read-only role.
    rows = conn.execute(
        "SELECT c.relname FROM pg_class c JOIN pg_namespace n ON n.oid = c.relnamespace "
        "WHERE n.nspname = %s AND c.relkind IN ('r', 'p') ORDER BY 1", (SCHEMA,)).fetchall()
    return [r[0] for r in rows]


def columns(conn, table):
    rows = conn.execute(
        "SELECT column_name, udt_name, (is_nullable = 'NO' AND column_default IS NULL "
        "AND is_identity = 'NO' AND is_generated = 'NEVER') AS required, is_nullable = 'NO' AS not_null "
        "FROM information_schema.columns WHERE table_schema = %s AND table_name = %s "
        "ORDER BY ordinal_position", (SCHEMA, table)).fetchall()
    return {r[0]: (r[1], r[2], r[3]) for r in rows}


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
        raise RefreshError("tables missing from tables.yml (nothing was written): "
                           + ", ".join(describe_sides(t, src_tables, dst_tables) for t in unknown))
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
        rule = classification["rules"].get(t)
        dst_cols = columns(dst, t)
        cols, problems, only_src, only_dst = plan_table(t, columns(src, t), dst_cols, rule)
        if problems:
            skipped.append(t)
            failures.extend(f"{t}: {p}" for p in problems)
            continue
        plan[t] = (cols, select_list(cols, rule, dst_cols))
        masked = sorted((rule or {}).get("mask", set()) & set(cols))
        diff = f" (masked columns: {','.join(masked)})" if masked else ""
        if only_src or only_dst:
            diff += f" (prod-only columns: {','.join(only_src) or '-'}; staging-only columns: {','.join(only_dst) or '-'})"
        log(f"PLAN {t}: prod rows={count(src, t)}, columns={len(cols)}{diff}")
    for t in skipped:
        log(f"SKIP {t}")

    # FK structure on staging.
    edges = fk_edges(dst)
    deps = defaultdict(set)
    for child, parent in edges:
        deps[child].add(parent)
    order = toposort(list(plan), deps)
    # A non-copy table with an FK into a copy table would block TRUNCATE. `personal` tables are
    # truncated together with their parent (never copied); anything else fails the run.
    truncate_only, blockers = split_fk_into_copy(edges, plan, classification)
    if blockers:
        raise RefreshError(describe_blockers(blockers, truncate_only))
    for t, parents in sorted(truncate_only.items()):
        log(f"PLAN {t}: truncated, not copied (FK to copy table {', '.join(parents)})")
    for child, parent in edges:
        if child in plan and parent not in plan and parent != child:
            log(f"NOTE {child} -> {parent}: reference into a non-copied table (values kept as is)")

    # OpenIddict* tables are staging_owned but written by the live staging app (logins, tokens), so
    # a content check would fail a correct copy. They are never in the TRUNCATE/COPY set (copy
    # tables are listed explicitly), so they are left out of the protected-table check.
    protected = [t for g in ("staging_owned", "personal") for t in dst_tables
                 if classify(t, classification) == g and not t.startswith("OpenIddict")
                 and t not in truncate_only]
    before = {t: (count(dst, t), table_hash(dst, t) if classify(t, classification) == "staging_owned" else None)
              for t in protected}

    if dry_run:
        log("DRY RUN: no write performed.")
        return failures
    if failures:  # all-or-nothing: a partly refreshed staging is worse than an untouched one
        raise RefreshError("plan has problems, nothing was written: " + "; ".join(failures))
    if not order:  # truncate_only is non-empty only when a copy table is planned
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
        dst.execute("TRUNCATE " + ", ".join(f"{SCHEMA}.{q(t)}" for t in order + sorted(truncate_only))
                    + " RESTART IDENTITY")
        for t in order:
            cl = ", ".join(q(c) for c in plan[t][0])
            with src.cursor().copy(
                    f"COPY (SELECT {plan[t][1]} FROM {SCHEMA}.{q(t)}) TO STDOUT (FORMAT BINARY)") as out, \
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
        # Verify BEFORE commit so a problem rolls everything back.
        for t in order:
            n_dst, n_src = count(dst, t), snapshot_counts[t]
            ok = "OK" if n_dst == n_src else "MISMATCH"
            log(f"VERIFY {t}: staging={n_dst} prod_snapshot={n_src} {ok}")
            if n_dst != n_src:
                raise RefreshError(f"{t}: row count mismatch after copy (rolled back)")
        for t, (c, h) in before.items():
            if c != count(dst, t) or (h is not None and h != table_hash(dst, t)):
                raise RefreshError(f"{t}: protected table changed during the run (rolled back)")
        log(f"VERIFY protected tables unchanged: {len(before)} checked.")
        dst.commit()
    except RefreshError:
        dst.rollback()
        raise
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

    return failures


ENV_SOURCE = "PROD_DB_READONLY_CONNECTION_STRING"
ENV_TARGET = "STAGING_DB_CONNECTION_STRING"
ENV_SSLROOTCERT = "PGSSLROOTCERT"  # optional path to a CA bundle (not a secret)


def read_connection_strings(env):
    """(source, target) connection strings from the environment (set by the shell or by run-local.py).
    Names the missing variables, never prints values."""
    missing = [n for n in (ENV_SOURCE, ENV_TARGET) if not (env.get(n) or "").strip()]
    if missing:
        raise RefreshError("environment variable(s) not set or empty: " + ", ".join(missing)
                           + " (see docs/development/staging-data-refresh.md, section Local run)")
    return env[ENV_SOURCE], env[ENV_TARGET]


def main(argv=None):
    ap = argparse.ArgumentParser()
    ap.add_argument("--tables", default=str(Path(__file__).with_name("tables.yml")))
    ap.add_argument("--dry-run", action="store_true")
    ap.add_argument("--sslrootcert", metavar="PATH",
                    default=os.environ.get(ENV_SSLROOTCERT),
                    help=f"CA bundle (PEM) used to verify the servers; default: {ENV_SSLROOTCERT} or 'system'")
    args = ap.parse_args(argv)
    try:
        classification = load_classification(args.tables)
        src_cs, dst_cs = read_connection_strings(os.environ)
        resolve_sslrootcert(args.sslrootcert)  # fail early, before any connection
        src = connect(parse_connection_string(src_cs, args.sslrootcert), True, "heblo-staging-refresh-src", "production")
        dst = connect(parse_connection_string(dst_cs, args.sslrootcert), args.dry_run, "heblo-staging-refresh-dst", "staging")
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
