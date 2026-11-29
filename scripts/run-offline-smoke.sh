#!/usr/bin/env bash
set -euo pipefail

if [[ "${1:-}" == "--inside-network-namespace" ]]; then
    shift
    if [[ "$EUID" -ne 0 ]]; then
        echo "run-offline-smoke.sh must enter the network namespace as root." >&2
        exit 2
    fi
    if [[ -z "${PHAROS_RUNNER_UID:-}" || -z "${PHAROS_RUNNER_GID:-}" ]]; then
        echo "The runner UID and GID were not preserved for the isolated command." >&2
        exit 2
    fi
    ip link set lo up
    exec setpriv --reuid="$PHAROS_RUNNER_UID" --regid="$PHAROS_RUNNER_GID" --init-groups env \
        HOME="${PHAROS_RUNNER_HOME:?}" \
        PATH="${PHAROS_RUNNER_PATH:?}" \
        VINTAGE_STORY="${PHAROS_RUNNER_VINTAGE_STORY:?}" \
        LD_LIBRARY_PATH="${PHAROS_RUNNER_LD_LIBRARY_PATH:-}" \
        DOTNET_ROOT="${PHAROS_RUNNER_DOTNET_ROOT:-/usr/share/dotnet}" \
        PHAROS_CACHE="${PHAROS_RUNNER_PHAROS_CACHE:-}" \
        CI=true \
        DOTNET_CLI_TELEMETRY_OPTOUT=1 \
        DOTNET_COVERAGE_TELEMETRY_OPTOUT=1 \
        "$@"
fi

if [[ "$#" -eq 0 ]]; then
    echo "Usage: run-offline-smoke.sh <command> [argument ...]" >&2
    exit 2
fi
if ! command -v sudo >/dev/null || ! command -v unshare >/dev/null; then
    echo "Offline smoke requires sudo and unshare on Linux." >&2
    exit 2
fi

exec sudo -n env \
    PHAROS_RUNNER_UID="$(id -u)" \
    PHAROS_RUNNER_GID="$(id -g)" \
    PHAROS_RUNNER_HOME="$HOME" \
    PHAROS_RUNNER_PATH="$PATH" \
    PHAROS_RUNNER_VINTAGE_STORY="${VINTAGE_STORY:-}" \
    PHAROS_RUNNER_LD_LIBRARY_PATH="${LD_LIBRARY_PATH:-}" \
    PHAROS_RUNNER_DOTNET_ROOT="${DOTNET_ROOT:-}" \
    PHAROS_RUNNER_PHAROS_CACHE="${PHAROS_CACHE:-}" \
    unshare --net -- "$0" --inside-network-namespace "$@"
