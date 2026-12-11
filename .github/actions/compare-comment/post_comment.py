"""Creates or updates one sticky pull request comment, and always writes the step summary."""

from __future__ import annotations

import argparse
import json
import os
import re
import sys
import urllib.error
import urllib.request
from pathlib import Path

MAX_BODY = 65000


def marker(key: str) -> str:
    return f"<!-- pharos-compare-comment:{re.sub(r'[^A-Za-z0-9_.-]', '_', key)} -->"


def github(token: str, method: str, url: str, payload: dict | None = None):
    request = urllib.request.Request(
        url,
        data=None if payload is None else json.dumps(payload).encode("utf-8"),
        method=method,
        headers={
            "Accept": "application/vnd.github+json",
            "Authorization": f"Bearer {token}",
            "User-Agent": "pharos-compare-comment",
        },
    )
    with urllib.request.urlopen(request, timeout=30) as response:
        return json.load(response)


def find_comment(call, comments_url: str, tag: str) -> int | None:
    page = 1
    while True:
        batch = call("GET", f"{comments_url}?per_page=100&page={page}")
        for comment in batch:
            # Only a bot's comment that starts with the tag: anyone can type the tag in a comment.
            if comment.get("user", {}).get("type") == "Bot" and (comment.get("body") or "").startswith(tag):
                return comment["id"]
        if len(batch) < 100:
            return None
        page += 1


def upsert(call, api: str, repository: str, number: int, key: str, body: str) -> str:
    tag = marker(key)
    payload = {"body": f"{tag}\n{body}"[:MAX_BODY]}
    comments_url = f"{api}/repos/{repository}/issues/{number}/comments"
    existing = find_comment(call, comments_url, tag)
    if existing is None:
        call("POST", comments_url, payload)
        return "created"
    call("PATCH", f"{api}/repos/{repository}/issues/comments/{existing}", payload)
    return "updated"


def main(argv: list[str], environment: dict[str, str], call=None) -> int:
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("comment", type=Path)
    parser.add_argument("--key", default="default")
    options = parser.parse_args(argv)
    body = options.comment.read_text(encoding="utf-8")

    summary = environment.get("GITHUB_STEP_SUMMARY")
    if summary:
        with open(summary, "a", encoding="utf-8") as output:
            output.write(body + "\n")

    event_path = environment.get("GITHUB_EVENT_PATH")
    event = json.loads(Path(event_path).read_text(encoding="utf-8")) if event_path else {}
    number = (event.get("pull_request") or {}).get("number")
    token = environment.get("GITHUB_TOKEN")
    if not number or not token:
        print("Not a pull request, or no token; the comparison is in the step summary.")
        return 0

    if call is None:
        def call(method, url, payload=None):
            return github(token, method, url, payload)

    try:
        action = upsert(call, environment.get("GITHUB_API_URL", "https://api.github.com"),
                        environment["GITHUB_REPOSITORY"], int(number), options.key, body)
    except urllib.error.HTTPError as error:
        if error.code not in (401, 403, 404):
            raise
        print(f"::notice::No permission to comment (HTTP {error.code}), as on a fork; see the step summary.")
        return 0
    print(f"Comment {action} on pull request #{number}.")
    return 0


if __name__ == "__main__":
    sys.exit(main(sys.argv[1:], dict(os.environ)))
