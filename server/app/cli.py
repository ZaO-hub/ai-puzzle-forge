"""Command line entry point.

    python -m app.cli serve --port 8077
    python -m app.cli issue-key --name unity-client --role unity-client
    python -m app.cli seed --count 12
    python -m app.cli seed-night-scripts --dir ../unity/Assets/Resources/night_scripts
    python -m app.cli generate-night-scripts --template lighthouse_hall_v1 --tier 1 --cycle 1 --count 5
    python -m app.cli generate-fragments
    python -m app.cli puzzle-bank --level 3 --room lighthouse_hall --count 2
    python -m app.cli keys
    python -m app.cli info
"""

from __future__ import annotations

import argparse
import json
import sys
from pathlib import Path

from .config import REPO_ROOT, get_settings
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


def cmd_seed_night_scripts(args: argparse.Namespace) -> int:
    container = _container()
    target = Path(args.dir) if args.dir else REPO_ROOT / "unity" / "Assets" / "Resources" / "night_scripts"
    if not target.exists():
        print(f"error: directory not found: {target}", file=sys.stderr)
        return 2
    items: list[dict] = []
    files = sorted(target.glob("*.json")) if target.is_dir() else [target]
    for file in files:
        try:
            data = json.loads(file.read_text(encoding="utf-8"))
        except (OSError, json.JSONDecodeError) as exc:
            print(f"error: could not read {file}: {exc}", file=sys.stderr)
            return 2
        if isinstance(data, list):
            items.extend(item for item in data if isinstance(item, dict))
        elif isinstance(data, dict):
            items.append(data)
    result = container.runs.import_night_scripts(items)
    print(result.model_dump_json(indent=2))
    return 1 if result.rejected else 0


def cmd_generate_night_scripts(args: argparse.Namespace) -> int:
    from .nightgen.service import render_nightgen_report

    container = _container()
    report = container.nightgen.generate_batch(
        template_id=args.template,
        tier=args.tier,
        cycle=args.cycle,
        count=max(1, int(args.count)),
        force_offline=bool(args.offline),
    )
    if args.report:
        target = Path(args.report)
        target.parent.mkdir(parents=True, exist_ok=True)
        target.write_text(render_nightgen_report(report), encoding="utf-8")
    print(json.dumps(report, ensure_ascii=False, indent=2))
    return 1 if report.get("errors") else 0


def cmd_generate_fragments(args: argparse.Namespace) -> int:
    container = _container()
    report = container.nightgen.generate_fragments(
        force_offline=bool(args.offline), variant=max(0, int(args.variant))
    )
    print(json.dumps(report, ensure_ascii=False, indent=2))
    return 1 if report.get("errors") else 0


def cmd_puzzle_bank(args: argparse.Namespace) -> int:
    from .puzzle_bank import PuzzleBank

    path = Path(args.file) if args.file else REPO_ROOT / "content" / "puzzle-bank.json"
    bank = PuzzleBank(path)
    errors = bank.validate()
    if args.level is None:
        print(
            json.dumps(
                {"summary": bank.summary(), "errors": errors},
                ensure_ascii=False,
                indent=2,
            )
        )
        return 1 if errors else 0
    if errors:
        print("puzzle bank has validation errors; fix them before drawing", file=sys.stderr)
        return 1
    excluded = [item.strip() for item in (args.exclude or "").split(",") if item.strip()]
    result = bank.draw(
        player_level=max(1, min(6, int(args.level))),
        room=args.room,
        mechanism_type=args.mechanism_type,
        count=max(1, int(args.count)),
        exclude_ids=excluded,
        seed=args.seed,
        diversify=not args.no_diversify,
        fallback=not args.no_fallback,
    )
    print(json.dumps(result, ensure_ascii=False, indent=2))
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
                "runs": container.store.count("runs"),
                "night_scripts": container.store.count("night_scripts"),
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

    seed_scripts = sub.add_parser("seed-night-scripts", help="import SceneScript v1 JSON files")
    seed_scripts.add_argument("--dir", default=None, help="directory or JSON file to import")
    seed_scripts.set_defaults(func=cmd_seed_night_scripts)

    generate = sub.add_parser("generate-night-scripts", help="generate night scripts from templates")
    generate.add_argument("--template", default=None, help="template id; omit to generate all")
    generate.add_argument("--tier", type=int, default=None)
    generate.add_argument("--cycle", type=int, default=None)
    generate.add_argument("--count", type=int, default=1)
    generate.add_argument("--offline", action="store_true", help="skip the LLM and use default fills")
    generate.add_argument("--report", default=None, help="write a Markdown report to this path")
    generate.set_defaults(func=cmd_generate_night_scripts)

    fragments = sub.add_parser("generate-fragments", help="generate narrative fragments from content/fragments.json")
    fragments.add_argument("--offline", action="store_true")
    fragments.add_argument("--variant", type=int, default=0)
    fragments.set_defaults(func=cmd_generate_fragments)

    puzzle_bank = sub.add_parser(
        "puzzle-bank",
        help="validate/summarize the puzzle bank, or draw a player-level distribution",
    )
    puzzle_bank.add_argument("--file", default=None, help="bank JSON; defaults to content/puzzle-bank.json")
    puzzle_bank.add_argument("--level", type=int, default=None, help="player level / tier 1..6; omit to summarize")
    puzzle_bank.add_argument("--room", default=None)
    puzzle_bank.add_argument("--mechanism-type", default=None)
    puzzle_bank.add_argument("--count", type=int, default=1)
    puzzle_bank.add_argument("--seed", default=None)
    puzzle_bank.add_argument("--exclude", default=None, help="comma-separated recently used puzzle ids")
    puzzle_bank.add_argument("--no-fallback", action="store_true", help="only exact difficulty matches")
    puzzle_bank.add_argument("--no-diversify", action="store_true", help="allow repeated mechanism types")
    puzzle_bank.set_defaults(func=cmd_puzzle_bank)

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
