#!/usr/bin/env python3
"""Render release notes that contain dates determined at publication time."""

from __future__ import annotations

import argparse
from datetime import date, datetime, timezone
from pathlib import Path


REPO_ROOT = Path(__file__).resolve().parents[1]


def add_months(value: date, months: int) -> date:
    """Add calendar months, clamping to the final day when the target month is shorter."""
    month_index = value.year * 12 + value.month - 1 + months
    year, month_zero = divmod(month_index, 12)
    month = month_zero + 1
    if month == 12:
        first_of_next_month = date(year + 1, 1, 1)
    else:
        first_of_next_month = date(year, month + 1, 1)
    last_day = (first_of_next_month - date.resolution).day
    return date(year, month, min(value.day, last_day))


def render(version: str, release_date: date) -> str:
    notes_path = REPO_ROOT / f"docs/releases/v{version}.md"
    notes = notes_path.read_text(encoding="utf-8")
    if version == "1.0.0":
        end_of_support = add_months(release_date, 12)
        notes = notes.replace("{{release_date}}", release_date.isoformat())
        notes = notes.replace("{{v2_end_of_support}}", end_of_support.isoformat())
        if "{{" in notes:
            raise ValueError("release notes contain an unreplaced date placeholder")
    elif "{{" in notes:
        raise ValueError(f"{notes_path.relative_to(REPO_ROOT)} contains unsupported date placeholders")
    return notes


def main() -> int:
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("version", help="release version, such as 1.0.0")
    parser.add_argument("output", type=Path, help="rendered notes output path")
    parser.add_argument("--as-of", type=date.fromisoformat, help="override UTC release date for verification")
    args = parser.parse_args()

    release_date = args.as_of or datetime.now(timezone.utc).date()
    try:
        notes = render(args.version, release_date)
    except (OSError, ValueError) as error:
        parser.error(str(error))
    args.output.write_text(notes, encoding="utf-8")
    print(f"Rendered release notes for {args.version} with support date {release_date.isoformat()}.")
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
