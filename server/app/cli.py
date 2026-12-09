"""Command line entry point.

    python -m app.cli serve --port 8077
    python -m app.cli issue-key --name unity-client --role unity-client
    python -m app.cli seed --count 12
    python -m app.cli keys
    python -m app.cli info
"""

from __future__ import annotations

import argparse
import json
import sys

from .config import get_settings
from .container import build_container
from .security import ALL_SCOPES, ROLE_PRESETS


def _container():
    settings = get_settings()
    settings.data_dir.mkdir(parents=True, exist_ok=True)
    return build_container(settings)


def cmd_serve(args: argparse.Namespace) -> int:
    import uvicorn

    from .main import create_app

    settings = get_settings()
    app = create_app(settings)
    uvicorn.run(app, host=args.host or settings.host, port=args.port or settings.port, log_level="info")
    return 0


def cmd_issue_key(args: argparse.Namespace) -> int:
    container = _container()
    scopes = args.scope or []
    if not args.role and not scopes:
        print("error: pass --role or at least one --scope", file=sys.stderr)
        return 2
    raw, record = container.auth.issue(
        args.name, role=args.role, scopes=scopes, expires_days=args.expires_days
    )
    summary = {
        "key_id": record["_id"],
        "name": record["name"],
        "role": record.get("role"),
        "scopes": record["scopes"],
        "expires_at": record.get("expires_at").isoformat() if record.get("expires_at") else None,
    }
    print(raw)
    print(json.dumps(summary, ensure_ascii=False), file=sys.stderr)
    return 0


def cmd_seed(args: argparse.Namespace) -> int:
    from .seed import seed_puzzles

    container = _container()
    created = seed_puzzles(container, count=args.count)
    print(json.dumps({"created": len(created), "ids": created}, ensure_ascii=False))
    return 0


def cmd_keys(_: argparse.Namespace) -> int:
    container = _container()
    rows = container.auth.list_keys()
    print(
        json.dumps(
            [
                {
                    "id": row["_id"],
                    "name": row["name"],
                    "role": row.get("role"),
                    "scopes": row.get("scopes"),
                    "revoked": bool(row.get("revoked")),
                }
                for row in rows
            ],
            ensure_ascii=False,
            indent=2,
        )
    )
    return 0


def cmd_info(_: argparse.Namespace) -> int:
    settings = get_settings()
    container = _container()
    print(
        json.dumps(
            {
                "app": settings.app_name,
                "version": settings.version,
                "env": settings.env,
                "storage": container.store.backend,
                "llm_mode": container.llm.mode,
                "puzzles": container.store.count("puzzles"),
                "players": container.store.count("players"),
                "sessions": container.store.count("sessions"),
                "roles": {role: list(scopes) for role, scopes in ROLE_PRESETS.items()},
                "scopes": list(ALL_SCOPES),
            },
            ensure_ascii=False,
            indent=2,
        )
    )
    return 0


def build_parser() -> argparse.ArgumentParser:
    parser = argparse.ArgumentParser(prog="puzzleforge", description="PuzzleForge API tooling")
    sub = parser.add_subparsers(dest="command", required=True)

    serve = sub.add_parser("serve", help="run the API server")
    serve.add_argument("--host", default=None)
    serve.add_argument("--port", type=int, default=None)
    serve.set_defaults(func=cmd_serve)

    issue = sub.add_parser("issue-key", help="issue an API key")
    issue.add_argument("--name", required=True)
    issue.add_argument("--role", choices=sorted(ROLE_PRESETS))
    issue.add_argument("--scope", action="append", choices=list(ALL_SCOPES))
    issue.add_argument("--expires-days", type=int, default=None)
    issue.set_defaults(func=cmd_issue_key)

    seed = sub.add_parser("seed", help="generate demo puzzles")
    seed.add_argument("--count", type=int, default=12)
    seed.set_defaults(func=cmd_seed)

    keys = sub.add_parser("keys", help="list API keys")
    keys.set_defaults(func=cmd_keys)

    info = sub.add_parser("info", help="print runtime configuration")
    info.set_defaults(func=cmd_info)
    return parser


def main(argv: list[str] | None = None) -> int:
    parser = build_parser()
    args = parser.parse_args(argv)
    return int(args.func(args))


if __name__ == "__main__":
    raise SystemExit(main())
