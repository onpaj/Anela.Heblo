#!/usr/bin/env python3
"""Local launcher for the staging data refresh (issue #4756).

Runs refresh.py on a host whose public IP is allowed in the production database firewall.
Dry run is the default; a real write needs the explicit --write flag.

Connection strings (Npgsql style) come from the environment, by name:
  PROD_DB_READONLY_CONNECTION_STRING   production, read-only role
  STAGING_DB_CONNECTION_STRING         staging, must be database Heblo_TST
or, when a variable is not set and --key-vault is given, from Azure Key Vault by secret name
(az keyvault secret show). Values are never printed, logged or passed as process arguments.

Execution gate: run it only after Ondra's explicit per-run approval that states the environment.
See docs/development/staging-data-refresh.md.
"""
import argparse
import os
import subprocess
import sys
from pathlib import Path

HERE = Path(__file__).resolve().parent
sys.path.insert(0, str(HERE))
import refresh  # noqa: E402
import fixtures  # noqa: E402
import shoptet_orders  # noqa: E402
import verify  # noqa: E402

# Environment variable -> default Key Vault secret name (names only).
KEY_VAULT_SECRETS = {
    refresh.ENV_SOURCE: "PROD-DB-READONLY-CONNECTION-STRING",
    refresh.ENV_TARGET: "STAGING-DB-CONNECTION-STRING",
}
STEPS = ("all", "db", "fixtures", "shoptet", "verify")
SHOPTET_TOKEN_SECRET = "SHOPTET-TEST-API-TOKEN"


def build_parser():
    ap = argparse.ArgumentParser(
        description="Run the staging data refresh locally. Dry run unless --write is given.",
        epilog="Connection strings are read from the environment variables "
               f"{refresh.ENV_SOURCE} and {refresh.ENV_TARGET} (never from arguments).")
    ap.add_argument("--steps", choices=STEPS, default="all",
                    help="db: copy production tables; fixtures: seed fictitious data for personal-data modules (needs only the "
                         "staging connection string); all (default): db, then fixtures; shoptet: mock orders in test store 780175 (never part of all); "
                         "verify: read-only checks of a finished refresh (never writes, never part of all)")
    mode = ap.add_mutually_exclusive_group()
    mode.add_argument("--dry-run", action="store_true", help="plan only, write nothing (default)")
    mode.add_argument("--write", action="store_true",
                      help="real run: write to Heblo_TST (db: truncate and copy; fixtures: replace fixture tables), only after a clean dry run and approval")
    ap.add_argument("--key-vault", metavar="VAULT_NAME",
                    help="resolve variables that are not set from this Azure Key Vault (needs `az login`)")
    ap.add_argument("--prod-secret-name", default=KEY_VAULT_SECRETS[refresh.ENV_SOURCE], metavar="NAME",
                    help="Key Vault secret name for the production read-only connection string")
    ap.add_argument("--staging-secret-name", default=KEY_VAULT_SECRETS[refresh.ENV_TARGET], metavar="NAME",
                    help="Key Vault secret name for the staging connection string")
    ap.add_argument("--shoptet-secret-name", default=SHOPTET_TOKEN_SECRET, metavar="NAME",
                    help="Key Vault secret name for the Shoptet test store token (step shoptet)")
    ap.add_argument("--weights-file", metavar="CSV", help="step shoptet: CSV code,quantity (production sales per code)")
    ap.add_argument("--abra-codes-file", metavar="FILE", help="step shoptet: product codes existing in the Abra test company")
    ap.add_argument("--days", type=int, default=shoptet_orders.DEFAULT_DAYS, help="step shoptet: days to spread orders over")
    ap.add_argument("--per-day", type=int, default=shoptet_orders.DEFAULT_PER_DAY, help="step shoptet: orders per day")
    ap.add_argument("--seed", default=None, help="step shoptet: random seed")
    ap.add_argument("--summary-file", metavar="PATH", help="step verify: also write the Markdown summary to this file")
    ap.add_argument("--api-url", metavar="URL", help="step verify: staging API base URL (default: the verify.py default)")
    ap.add_argument("--tolerance-percent", type=float, default=None, help="step verify: allowed row count drift in percent of production")
    ap.add_argument("--tolerance-min-rows", type=int, default=None, help="step verify: allowed row count drift is at least this many rows")
    ap.add_argument("--sslrootcert", metavar="PATH", default=os.environ.get(refresh.ENV_SSLROOTCERT),
                    help="CA bundle (PEM) to verify the servers; default: PGSSLROOTCERT or the OS trust store")
    return ap


def read_key_vault_secret(vault, secret_name, runner=subprocess.run):
    """Value of a Key Vault secret via az. Value only in the return value; az stderr is never shown."""
    try:
        result = runner(["az", "keyvault", "secret", "show", "--vault-name", vault, "--name", secret_name,
                         "--query", "value", "--output", "tsv"],
                        capture_output=True, text=True, check=False)
    except OSError:
        raise refresh.RefreshError("Azure CLI (az) not found") from None
    value = (result.stdout or "").strip()
    if result.returncode != 0 or not value:
        raise refresh.RefreshError(f"cannot read Key Vault secret {secret_name} (details withheld)")
    return value


def needed_variables(steps):
    """Connection-string variables a step needs: the fixtures step never touches production."""
    if steps == "shoptet":
        return (shoptet_orders.ENV_TOKEN,)
    return (refresh.ENV_TARGET,) if steps == "fixtures" else (refresh.ENV_SOURCE, refresh.ENV_TARGET)


def optional_variables(steps):
    """Variables a step uses when available; a missing one is not an error (verify marks that check SKIPPED)."""
    return (shoptet_orders.ENV_TOKEN,) if steps == "verify" else ()


def resolve_environment(env, args, reader=read_key_vault_secret):
    """Environment with the needed connection strings set: existing variables win, the rest comes from
    Key Vault when --key-vault is given. Returns a new dict."""
    out = dict(env)
    names = {refresh.ENV_SOURCE: args.prod_secret_name, refresh.ENV_TARGET: args.staging_secret_name,
             shoptet_orders.ENV_TOKEN: args.shoptet_secret_name}
    for var in needed_variables(args.steps):
        secret_name = names[var]
        if (out.get(var) or "").strip():
            continue
        if args.key_vault:
            out[var] = reader(args.key_vault, secret_name)
    if args.key_vault:
        for var in optional_variables(args.steps):
            if not (out.get(var) or "").strip():
                try:
                    out[var] = reader(args.key_vault, names[var])
                except refresh.RefreshError:
                    pass  # optional: the dependent check is reported as SKIPPED
    return out


def verify_argv(args):
    argv = ["--sslrootcert", args.sslrootcert] if args.sslrootcert else []
    for flag, value in (("--summary-file", args.summary_file), ("--api-url", args.api_url),
                        ("--tolerance-percent", args.tolerance_percent),
                        ("--tolerance-min-rows", args.tolerance_min_rows)):
        if value is not None:
            argv += [flag, str(value)]
    return argv


def refresh_argv(args):
    argv = [] if args.write else ["--dry-run"]
    if args.sslrootcert:
        argv += ["--sslrootcert", args.sslrootcert]
    return argv


def shoptet_argv(args):
    argv = ["--weights-file", args.weights_file, "--abra-codes-file", args.abra_codes_file,
            "--days", str(args.days), "--per-day", str(args.per_day)]
    if args.seed is not None:
        argv += ["--seed", args.seed]
    return argv + (["--write"] if args.write else [])


def main(argv=None, env=None, refresh_main=refresh.main, reader=read_key_vault_secret,
         fixtures_main=fixtures.main, shoptet_main=shoptet_orders.main, verify_main=verify.main):
    args = build_parser().parse_args(argv)
    env = os.environ if env is None else env
    try:
        resolved = resolve_environment(env, args, reader)
        if args.steps == "shoptet" and not (args.weights_file and args.abra_codes_file):
            raise refresh.RefreshError("step shoptet needs --weights-file and --abra-codes-file")
        if args.steps in ("fixtures", "shoptet"):  # production is not needed (and must not be required) for fixtures
            missing = [n for n in needed_variables(args.steps) if not (resolved.get(n) or "").strip()]
            if missing:
                raise refresh.RefreshError("environment variable(s) not set or empty: " + ", ".join(missing)
                                           + " (see docs/development/staging-data-refresh.md, section Local run)")
        else:
            refresh.read_connection_strings(resolved)  # names the missing variables, never values
    except refresh.RefreshError as e:
        print(f"ERROR: {e}")
        return 1
    if args.steps == "verify" and args.write:
        print("ERROR: step verify is read-only; --write cannot be combined with it")
        return 1
    mode = "WRITE" if args.write else ("read-only" if args.steps == "verify" else "dry run")
    print(f"Staging refresh: steps={args.steps}, mode={mode}")
    # refresh.main reads os.environ; set only these two names, in this process only.
    for var in needed_variables(args.steps):
        os.environ[var] = resolved[var]
    for var in optional_variables(args.steps):
        if (resolved.get(var) or "").strip():
            os.environ[var] = resolved[var]
    if args.steps == "verify":  # read-only checks; never part of --steps all
        return verify_main(verify_argv(args))
    if args.steps == "shoptet":  # external write (Shoptet test store 780175 only); the token stays in os.environ
        return shoptet_main(shoptet_argv(args))
    if args.steps in ("all", "db"):
        rc = refresh_main(refresh_argv(args))
        if rc != 0 or args.steps == "db":
            return rc
    return fixtures_main(refresh_argv(args))


if __name__ == "__main__":
    sys.exit(main())
