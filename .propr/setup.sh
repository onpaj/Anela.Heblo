#!/usr/bin/env bash
#
# ProPR repo setup hook. Runs as `node` (no sudo) in every agent container,
# in the repository workspace, before the agent starts. Failures are reported
# but don't stop the run.
#
# The personal ProPR stack's agent image already ships the .NET 8 SDK (an
# overlay on the ProPR bundle image, see onpaj/propr-setup
# docs/guides/agent-image-dotnet.md). After a ProPR upgrade that overlay is
# missing until it is rebuilt, so this hook installs .NET per run as a fallback
# instead of leaving the agent to do it mid-task.
set -euo pipefail

readonly DOTNET_CHANNEL="8.0"
readonly FALLBACK_DIR="${HOME}/.dotnet"
readonly SHIM="${HOME}/.local/bin/dotnet"   # ~/.local/bin is first on the agent's PATH

has_sdk() {
  command -v dotnet >/dev/null 2>&1 && dotnet --list-sdks | grep -q "^${DOTNET_CHANNEL}\."
}

install_fallback() {
  echo "setup: no .NET ${DOTNET_CHANNEL} SDK in the agent image; installing into ${FALLBACK_DIR}"
  local installer
  installer="$(mktemp)"
  curl -fsSL https://dot.net/v1/dotnet-install.sh -o "${installer}"
  bash "${installer}" --channel "${DOTNET_CHANNEL}" --install-dir "${FALLBACK_DIR}" >/dev/null
  rm -f "${installer}"

  # A wrapper, not a symlink: exports from this hook don't reach the agent.
  # The stock image lacks libicu, so default to invariant globalization.
  mkdir -p "$(dirname "${SHIM}")"
  cat >"${SHIM}" <<EOF
#!/bin/sh
export DOTNET_ROOT="${FALLBACK_DIR}"
export DOTNET_CLI_TELEMETRY_OPTOUT=1 DOTNET_NOLOGO=1
export DOTNET_SYSTEM_GLOBALIZATION_INVARIANT="\${DOTNET_SYSTEM_GLOBALIZATION_INVARIANT:-1}"
exec "${FALLBACK_DIR}/dotnet" "\$@"
EOF
  chmod +x "${SHIM}"
}

if has_sdk; then
  echo "setup: dotnet $(dotnet --version) from the agent image"
else
  install_fallback
  has_sdk || { echo "setup: .NET install failed" >&2; exit 1; }
  echo "setup: dotnet $(dotnet --version) installed (fallback, invariant globalization)"
fi
