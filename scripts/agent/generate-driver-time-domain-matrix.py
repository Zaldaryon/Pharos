#!/usr/bin/env python3
"""Generate the checked-in matrix of public driver methods and their time domains."""

from __future__ import annotations

import os
import subprocess
from pathlib import Path


ROOT = Path(__file__).resolve().parents[2]
PROJECT = ROOT / "tests/Zaldaryon.Pharos.Tests/Zaldaryon.Pharos.Tests.csproj"
FILTER = "FullyQualifiedName~DriverTimeDomainMatrixTests.GeneratedDriverTimeDomainMatrix_IsCurrent"


def main() -> int:
    environment = os.environ.copy()
    environment["PHAROS_UPDATE_DRIVER_TIME_DOMAIN_MATRIX"] = "1"
    result = subprocess.run(
        ["dotnet", "test", str(PROJECT), "--no-restore", "--filter", FILTER],
        cwd=ROOT,
        env=environment,
        check=False,
    )
    return result.returncode


if __name__ == "__main__":
    raise SystemExit(main())
