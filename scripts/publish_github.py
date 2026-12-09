"""Create a GitHub repository and push the local history.

Uses the GitHub REST API to create the repository and Dulwich to push, so it
works without a git binary or the gh CLI.

    export GITHUB_TOKEN=ghp_xxx            # classic PAT with `repo` scope
    python scripts/publish_github.py --name ai-puzzle-forge --private

The token is only used in-process; it is never written to disk or to .git/config
(the remote is stored without credentials).
"""

from __future__ import annotations

import argparse
import os
import sys
from pathlib import Path

import httpx

REPO_ROOT = Path(__file__).resolve().parents[1]
API = "https://api.github.com"


def api_headers(token: str) -> dict[str, str]:
    return {
        "Authorization": f"Bearer {token}",
        "Accept": "application/vnd.github+json",
        "X-GitHub-Api-Version": "2022-11-28",
        "User-Agent": "puzzleforge-publisher",
    }


def main() -> int:
    parser = argparse.ArgumentParser()
    parser.add_argument("--token", default=os.environ.get("GITHUB_TOKEN", ""))
    parser.add_argument("--name", default="ai-puzzle-forge")
    parser.add_argument("--description", default="AI 驱动的智能解谜游戏生成系统 | Unity + GPT-4 + MongoDB")
    parser.add_argument("--private", action="store_true")
    parser.add_argument("--branch", default="main")
    options = parser.parse_args()

    token = options.token.strip()
    if not token:
        print("error: pass --token or set GITHUB_TOKEN", file=sys.stderr)
        return 2

    with httpx.Client(timeout=45.0) as http:
        headers = api_headers(token)
        user = http.get(f"{API}/user", headers=headers)
        if user.status_code != 200:
            print(f"error: cannot authenticate with GitHub ({user.status_code}): {user.text[:200]}", file=sys.stderr)
            return 1
        owner = user.json()["login"]
        print(f"authenticated as {owner}")

        payload = {
            "name": options.name,
            "description": options.description,
            "private": bool(options.private),
            "has_issues": True,
            "has_wiki": False,
            "auto_init": False,
        }
        created = http.post(f"{API}/user/repos", headers=headers, json=payload)
        if created.status_code == 201:
            repo = created.json()
            print(f"repository created: {repo['html_url']}")
        elif created.status_code == 422:
            print("repository already exists, reusing it")
            repo = http.get(f"{API}/repos/{owner}/{options.name}", headers=headers).json()
        else:
            print(f"error: create failed ({created.status_code}): {created.text[:300]}", file=sys.stderr)
            return 1

    html_url = repo["html_url"]
    clone_url = repo["clone_url"]
    print(f"pushing {options.branch} -> {clone_url}")

    from dulwich import porcelain

    local = porcelain.open_repo(str(REPO_ROOT))
    remote = f"https://x-access-token:{token}@github.com/{owner}/{options.name}.git"
    try:
        result = porcelain.push(
            local,
            remote_location=remote,
            refspecs=f"refs/heads/{options.branch}:refs/heads/{options.branch}",
        )
    except Exception as exc:  # noqa: BLE001 - surface the reason to the operator
        print(f"error: push failed: {exc}", file=sys.stderr)
        return 1

    # store the remote without credentials so later pushes can use a helper
    try:
        porcelain.remote_add(local, "origin", clone_url)
    except Exception:
        pass

    print(f"push result: {result}")
    print(f"done: {html_url}")
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
