#!/usr/bin/env bash
# Kept for compatibility with the CI call site; package contents are checked by package ID.
set -euo pipefail

if [[ "$#" -lt 1 || "$#" -gt 2 ]]; then
    echo "Usage: scripts/check-tool-package.sh <package.nupkg> [Vintage Story install]" >&2
    exit 2
fi

if [[ "$#" -eq 2 ]]; then
    exec python3 "$(dirname "$0")/check_package_contents.py" --game-install "$2" "$1"
fi

exec python3 "$(dirname "$0")/check_package_contents.py" "$1"
