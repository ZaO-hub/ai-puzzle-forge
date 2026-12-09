"""End-to-end demo client.

Talks to a running PuzzleForge API over real HTTP and walks the whole loop:
health -> session -> hint -> wrong answer -> answer reveal (admin) -> correct
answer -> profile -> recommendations -> analytics -> telemetry.

Usage:
    python scripts/demo_client.py --api-key <key> --admin-key <key>
"""

from __future__ import annotations

import argparse
import json
import sys
from typing import Any

import httpx


def show(title: str, payload: Any) -> None:
    print(f"\n=== {title} ===")
    if isinstance(payload, (dict, list)):
        print(json.dumps(payload, ensure_ascii=False, indent=2)[:1400])
    else:
        print(payload)


def main() -> int:
    parser = argparse.ArgumentParser()
    parser.add_argument("--base-url", default="http://127.0.0.1:8077")
    parser.add_argument("--api-key", required=True, help="unity-client key")
    parser.add_argument("--admin-key", required=True, help="admin key (for answer reveal)")
    parser.add_argument("--player", default="demo-player")
    parser.add_argument("--theme", default="古墓探险")
    options = parser.parse_args()

    game = {"X-API-Key": options.api_key}
    admin = {"X-API-Key": options.admin_key}
    base = options.base_url.rstrip("/")

    with httpx.Client(base_url=base, timeout=30.0) as http:
        health = http.get("/v1/health").json()
        show("health", health)
        if health.get("status") != "ok":
            print("service is not healthy", file=sys.stderr)
            return 1

        session = http.post(
            "/v1/sessions",
            headers=game,
            json={"player_id": options.player, "size": 3, "theme": options.theme},
        )
        session.raise_for_status()
        session = session.json()
        show(
            "session started",
            {
                "session_id": session["id"],
                "target_rating": session["target_rating"],
                "puzzles": [
                    {"title": p["title"], "type": p["type"], "difficulty": p["difficulty"]}
                    for p in session["puzzles"]
                ],
            },
        )

        puzzle = session["puzzles"][0]
        puzzle_id = puzzle["id"]
        print(f"\n--- 谜题：{puzzle['title']}（难度 {puzzle['difficulty']}）---")
        print(puzzle["narrative"])
        for index, clue in enumerate(puzzle["clues"], start=1):
            print(f"  线索 {index}: {clue}")

        hint = http.post(
            f"/v1/sessions/{session['id']}/hints", headers=game, json={"puzzle_id": puzzle_id}
        ).json()
        show("hint level 1", hint)

        wrong = http.post(
            f"/v1/sessions/{session['id']}/attempts",
            headers=game,
            json={"puzzle_id": puzzle_id, "answer": "我先随便猜一个", "time_spent_seconds": 15},
        ).json()
        show("wrong answer feedback", {"correct": wrong["correct"], "feedback": wrong["feedback"]})

        revealed = http.post(f"/v1/puzzles/{puzzle_id}/reveal", headers=admin).json()
        show("answer revealed by admin key", {"answer": revealed["answer"]})

        solved = http.post(
            f"/v1/sessions/{session['id']}/attempts",
            headers=game,
            json={
                "puzzle_id": puzzle_id,
                "answer": revealed["answer"],
                "time_spent_seconds": 96,
            },
        ).json()
        show(
            "correct answer",
            {
                "correct": solved["correct"],
                "score": solved["score"],
                "rating": f"{solved['rating_before']} -> {solved['rating_after']}",
                "feedback": solved["feedback"],
            },
        )

        profile = http.get(f"/v1/players/{options.player}/profile", headers=game).json()
        show("player profile", profile)

        recommendations = http.get(
            f"/v1/players/{options.player}/recommendations", headers=game
        ).json()
        show(
            "recommendations",
            [
                {"title": item["title"], "reason": item["reason"], "score": item["score"]}
                for item in recommendations["items"]
            ],
        )

        http.post(
            "/v1/events",
            headers=game,
            json={
                "events": [
                    {"name": "hint_viewed", "player_id": options.player, "puzzle_id": puzzle_id, "payload": {"level": 1}},
                    {"name": "puzzle_solved", "player_id": options.player, "puzzle_id": puzzle_id, "payload": {"score": solved["score"]}},
                ]
            },
        )

        overview = http.get("/v1/analytics/overview", headers=admin).json()
        show(
            "analytics overview",
            {
                "generated_puzzles": overview["generated_puzzles"],
                "sessions": overview["sessions"],
                "attempts": overview["attempts"],
                "solve_rate": overview["solve_rate"],
                "hint_rate": overview["hint_rate"],
                "llm_calls": overview["llm_calls"],
                "llm_cost_usd": overview["llm_cost_usd"],
                "p95_latency_ms": overview["p95_latency_ms"],
            },
        )

    print("\n✅ 全链路演示完成。")
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
