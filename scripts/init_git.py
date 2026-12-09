"""Create the local git repository without requiring a git binary.

Dulwich is used as a pure-Python git implementation so the project can be
versioned, bundled and pushed from environments where git is not installed.

Usage:
    python scripts/init_git.py [--message "feat: ..."]
"""

from __future__ import annotations

import argparse
import os
import sys
from pathlib import Path

REPO_ROOT = Path(__file__).resolve().parents[1]

SKIP_DIRS = {
    ".git",
    "__pycache__",
    ".pytest_cache",
    ".ruff_cache",
    ".venv",
    "venv",
    "Library",
    "Temp",
    "Logs",
    "obj",
    "Build",
    "Builds",
    "UserSettings",
    "node_modules",
}
SKIP_FILES = {".env", ".env.local", "issued_keys.json", ".DS_Store", "Thumbs.db"}


def collect_files() -> list[str]:
    files: list[str] = []
    for root, dirs, names in os.walk(REPO_ROOT):
        dirs[:] = [d for d in dirs if d not in SKIP_DIRS]
        for name in names:
            if name in SKIP_FILES or name.endswith((".pyc", ".pyo")):
                continue
            path = Path(root) / name
            files.append(str(path.relative_to(REPO_ROOT)).replace("\\", "/"))
    return sorted(files)


def main() -> int:
    parser = argparse.ArgumentParser()
    parser.add_argument(
        "--message",
        default=(
            "feat: PuzzleForge v1.0 - AI puzzle generation with adaptive difficulty\n\n"
            "- FastAPI backend: 20 endpoints, API-key scopes, rate limiting, audit log\n"
            "- GPT-4 generator with JSON schema validation, spoiler guard, offline forge\n"
            "- Elo difficulty engine with calibration and explainable recommendations\n"
            "- Unity client: transport, session state machine, tiered hints, telemetry\n"
            "- 9 design documents, docker-compose, CI workflow, 46 tests"
        ),
    )
    args = parser.parse_args()

    from dulwich import porcelain

    if (REPO_ROOT / ".git").exists():
        repo = porcelain.open_repo(str(REPO_ROOT))
    else:
        repo = porcelain.init(str(REPO_ROOT))
    files = collect_files()
    if not files:
        print("no files to add", file=sys.stderr)
        return 1
    added, ignored = porcelain.add(repo, files)
    author = b"PuzzleForge Contributors <dev@puzzleforge.invalid>"
    sha = porcelain.commit(repo, message=args.message, author=author, committer=author)
    print(f"repository : {REPO_ROOT}")
    print(f"files      : {len(added)} added ({len(ignored)} ignored)")
    print(f"commit     : {sha.decode()}")
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
