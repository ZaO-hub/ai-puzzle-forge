#!/usr/bin/env python3
"""M6 sandbox evaluation: call /v1/sandbox/generate N times and write a report.

Example (server must be started with PUZZLEFORGE_SANDBOX_ENABLED=true):

    python scripts/sandbox_eval.py --api-key <admin-key> --variant free_v1 \
        --count 30 --tier-min 1 --tier-max 2 --report docs/reports/sandbox-report.md

The script records every response (including 422/429 failures) in JSONL and
renders a Markdown summary with schema / solver / spoiler pass rates, latency,
token and cost metrics, plus the M6 go/no-go conclusion.
"""

from __future__ import annotations

import argparse
import json
import os
import statistics
import sys
import time
import urllib.error
import urllib.request
from pathlib import Path
from typing import Any

REPO_ROOT = Path(__file__).resolve().parents[1]
DEFAULT_THEME = "雾港灯塔 · 门厅"


def _p95(values: list[float]) -> float:
    if not values:
        return 0.0
    ordered = sorted(values)
    index = min(len(ordered) - 1, int(round(0.95 * (len(ordered) - 1))))
    return float(ordered[index])


def _post_generate(base_url: str, api_key: str, body: dict[str, Any], timeout: float) -> tuple[int, dict[str, Any]]:
    url = base_url.rstrip("/") + "/v1/sandbox/generate"
    data = json.dumps(body, ensure_ascii=False).encode("utf-8")
    request = urllib.request.Request(
        url,
        data=data,
        method="POST",
        headers={
            "Content-Type": "application/json",
            "Accept": "application/json",
            "X-API-Key": api_key,
        },
    )
    try:
        with urllib.request.urlopen(request, timeout=timeout) as response:
            return int(response.status), json.loads(response.read().decode("utf-8"))
    except urllib.error.HTTPError as exc:
        raw = exc.read().decode("utf-8", errors="replace")
        try:
            return int(exc.code), json.loads(raw)
        except json.JSONDecodeError:
            return int(exc.code), {"error": {"code": "http_error", "message": raw}}
    except Exception as exc:  # network / timeout
        return 0, {"error": {"code": "network_error", "message": f"{type(exc).__name__}: {exc}"}}


def run_eval(args: argparse.Namespace, api_key: str) -> list[dict[str, Any]]:
    records: list[dict[str, Any]] = []
    tiers = list(range(args.tier_min, args.tier_max + 1))
    for index in range(args.count):
        tier = tiers[index % len(tiers)]
        body: dict[str, Any] = {
            "theme": args.theme,
            "tier": tier,
            "prompt_variant": args.variant,
        }
        if args.seed_start is not None:
            body["seed"] = int(args.seed_start) + index
        if args.notes:
            body["notes"] = args.notes
        started = time.perf_counter()
        status, payload = _post_generate(args.base_url, api_key, body, args.timeout)
        elapsed_ms = int((time.perf_counter() - started) * 1000)
        record: dict[str, Any] = {
            "index": index,
            "tier": tier,
            "seed": body.get("seed"),
            "variant": args.variant,
            "status_code": status,
        }
        if status == 200 and isinstance(payload, dict) and isinstance(payload.get("meta"), dict):
            meta = payload["meta"]
            validation = meta.get("validation") or {}
            record.update(
                {
                    "sandbox_id": payload.get("sandbox_id"),
                    "schema_ok": bool(validation.get("schema_ok")),
                    "solver_ok": bool(validation.get("solver_ok")),
                    "spoiler_ok": bool(validation.get("spoiler_ok")),
                    "latency_ms": int(meta.get("latency_ms") or 0),
                    "prompt_tokens": int(meta.get("prompt_tokens") or 0),
                    "completion_tokens": int(meta.get("completion_tokens") or 0),
                    "cost_usd": float(meta.get("cost_usd") or 0.0),
                    "cached": bool(meta.get("cached")),
                    "errors": list(validation.get("errors") or []),
                }
            )
        else:
            error = (payload or {}).get("error") or {}
            details = error.get("details") or {}
            errors = []
            if isinstance(details, dict):
                errors = list(details.get("errors") or [])
            if not errors and error.get("message"):
                errors = [str(error.get("message"))]
            details = details if isinstance(details, dict) else {}
            record.update(
                {
                    "schema_ok": False,
                    "solver_ok": False,
                    "spoiler_ok": False,
                    "latency_ms": int(details.get("latency_ms") or elapsed_ms),
                    "prompt_tokens": int(details.get("prompt_tokens") or 0),
                    "completion_tokens": int(details.get("completion_tokens") or 0),
                    "cost_usd": float(details.get("cost_usd") or 0.0),
                    "cached": False,
                    "error_code": error.get("code"),
                    "errors": errors,
                }
            )
        records.append(record)
        print(
            f"[{index + 1}/{args.count}] tier={tier} status={status} "
            f"schema={record.get('schema_ok')} solver={record.get('solver_ok')} "
            f"spoiler={record.get('spoiler_ok')} latency={record.get('latency_ms')}ms",
            file=sys.stderr,
        )
    return records


def render_report(records: list[dict[str, Any]], args: argparse.Namespace) -> str:
    total = len(records)
    schema_ok = sum(1 for r in records if r.get("schema_ok"))
    solver_ok = sum(1 for r in records if r.get("solver_ok"))
    validated = [r for r in records if r.get("status_code") == 200]
    spoiler_bad = sum(1 for r in validated if not r.get("spoiler_ok"))
    status_ok = len(validated)
    cached = sum(1 for r in records if r.get("cached"))
    latencies = [float(r.get("latency_ms") or 0) for r in records]
    prompt_tokens = sum(int(r.get("prompt_tokens") or 0) for r in records)
    completion_tokens = sum(int(r.get("completion_tokens") or 0) for r in records)
    total_cost = sum(float(r.get("cost_usd") or 0.0) for r in records)
    avg_latency = statistics.mean(latencies) if latencies else 0.0
    schema_rate = schema_ok / total if total else 0.0
    solver_rate = solver_ok / total if total else 0.0
    spoiler_rate = spoiler_bad / len(validated) if validated else 0.0
    spoiler_text = (
        f"{spoiler_bad}/{len(validated)} ({spoiler_rate:.1%})" if validated else "0/0 (—)"
    )
    adopt = solver_rate >= 0.80 and spoiler_rate == 0.0

    lines = [
        "# M6 Sandbox 生成评估报告",
        "",
        f"- 生成时间：{time.strftime('%Y-%m-%d %H:%M:%S')}",
        f"- 接口：`POST {args.base_url.rstrip('/')}/v1/sandbox/generate`",
        f"- 变体：`{args.variant}`，样本数：{total}，tier：{args.tier_min}–{args.tier_max}",
        f"- 主题：{args.theme}",
        "",
        "## 指标",
        "",
        "| 指标 | 结果 |",
        "| --- | ---: |",
        f"| HTTP 200 比率 | {status_ok}/{total} ({status_ok / total if total else 0:.1%}) |",
        f"| Schema 通过率 | {schema_ok}/{total} ({schema_rate:.1%}) |",
        f"| 求解器通过率 | {solver_ok}/{total} ({solver_rate:.1%}) |",
        f"| 泄题率（生成成功脚本中） | {spoiler_text} |",
        f"| 缓存命中 | {cached} |",
        f"| 平均延迟 | {avg_latency:.1f} ms |",
        f"| P95 延迟 | {_p95(latencies):.1f} ms |",
        f"| 平均 prompt tokens | {prompt_tokens / total if total else 0:.1f} |",
        f"| 平均 completion tokens | {completion_tokens / total if total else 0:.1f} |",
        f"| 平均单脚本成本 | ${total_cost / total if total else 0:.6f} |",
        f"| 总成本 | ${total_cost:.6f} |",
        "",
        "## 结论",
        "",
        (
            "求解器通过率 ≥ 80% 且泄题率 = 0，**建议进入主线采用评估**（仍需人工试玩与内容评审）。"
            if adopt
            else "未达到“求解器通过率 ≥ 80% 且泄题率 = 0”的门槛，**不建议在主线启用自由生成**；"
            "主线继续使用 M4 模板填槽。"
        )
        + f" 本报告样本数 {total}，覆盖变体 `{args.variant}`、tier {args.tier_min}–{args.tier_max}；"
        "上线前请扩大样本并补充人工试玩评分。",
        "",
        "## 逐条结果",
        "",
        "| # | tier | HTTP | schema | solver | spoiler | latency(ms) | cost($) | errors |",
        "| ---: | ---: | ---: | --- | --- | --- | ---: | ---: | --- |",
    ]
    for record in records:
        errors = record.get("errors") or []
        error_text = "; ".join(str(e) for e in errors[:2])
        if len(errors) > 2:
            error_text += f" … (+{len(errors) - 2})"
        lines.append(
            f"| {record.get('index')} | {record.get('tier')} | {record.get('status_code')} | "
            f"{record.get('schema_ok')} | {record.get('solver_ok')} | {record.get('spoiler_ok')} | "
            f"{record.get('latency_ms')} | {float(record.get('cost_usd') or 0):.6f} | {error_text} |"
        )
    return "\n".join(lines) + "\n"


def main(argv: list[str] | None = None) -> int:
    parser = argparse.ArgumentParser(description="M6 sandbox evaluation runner")
    parser.add_argument("--base-url", default="http://127.0.0.1:8077")
    parser.add_argument("--api-key", default=os.environ.get("SANDBOX_API_KEY", ""))
    parser.add_argument("--variant", choices=["free_v1", "free_v2"], default="free_v1")
    parser.add_argument("--count", type=int, default=30)
    parser.add_argument("--tier-min", type=int, default=1)
    parser.add_argument("--tier-max", type=int, default=2)
    parser.add_argument("--theme", default=DEFAULT_THEME)
    parser.add_argument("--notes", default=None)
    parser.add_argument("--seed-start", type=int, default=None)
    parser.add_argument("--timeout", type=float, default=90.0)
    parser.add_argument("--report", default=str(REPO_ROOT / "docs" / "reports" / "sandbox-report.md"))
    parser.add_argument("--jsonl", default=str(REPO_ROOT / "docs" / "reports" / "sandbox-raw.jsonl"))
    args = parser.parse_args(argv)
    if not args.api_key:
        print("error: pass --api-key or set SANDBOX_API_KEY", file=sys.stderr)
        return 2
    if args.count <= 0 or args.tier_min < 1 or args.tier_max > 6 or args.tier_min > args.tier_max:
        print("error: invalid count/tier range", file=sys.stderr)
        return 2
    records = run_eval(args, args.api_key)
    report_path = Path(args.report)
    report_path.parent.mkdir(parents=True, exist_ok=True)
    report_path.write_text(render_report(records, args), encoding="utf-8")
    jsonl_path = Path(args.jsonl)
    jsonl_path.parent.mkdir(parents=True, exist_ok=True)
    jsonl_path.write_text(
        "\n".join(json.dumps(r, ensure_ascii=False) for r in records) + "\n", encoding="utf-8"
    )
    print(f"report: {report_path}")
    print(f"raw: {jsonl_path}")
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
