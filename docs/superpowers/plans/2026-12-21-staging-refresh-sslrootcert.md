# Staging refresh: configurable sslrootcert (issue #4759)

**Goal:** let `refresh.py` / `run-local.py` verify TLS against a CA bundle file, keeping `verify-full`.

1. `refresh.py`: add `resolve_sslrootcert` (`system` default; existing file path otherwise; missing file => `RefreshError`), `parse_connection_string(cs, sslrootcert=None)`, `--sslrootcert` option defaulting to `PGSSLROOTCERT`, early check in `main`.
2. `run-local.py`: `--sslrootcert` (default `PGSSLROOTCERT`), forwarded to `refresh.py`.
3. Tests: default `system`, file override keeps `verify-full`, missing file error, launcher forwarding.
4. Docs: new "TLS root CA" section in `docs/development/staging-data-refresh.md`.

Out of scope: installing the CA on any machine.
