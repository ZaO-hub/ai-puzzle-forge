"""Monte-Carlo check of the adaptive difficulty loop.

Simulates a player whose *true* skill never changes while the platform only
knows a noisy estimate, and verifies two claims used in the design doc:

1. the observed solve rate converges to the 70 % target instead of drifting;
2. the puzzle difficulty model converges towards the ground truth.

The pool starts from difficulty labels with a realistic labelling error
(sigma = 100 Elo) instead of a random rating, mirroring how v1 content is
produced: the designer picks 1-100, the server maps it to Elo.

Run: python scripts/simulate_adaptive.py
"""

from __future__ import annotations

import random
import statistics
import sys
from pathlib import Path

SERVER_DIR = Path(__file__).resolve().parents[1] / "server"
sys.path.insert(0, str(SERVER_DIR))

from app.difficulty import (  # noqa: E402
    expected_score,
    target_rating,
    update_player_rating,
    update_puzzle_rating,
)

ATTEMPTS = 600
POOL_SIZE = 300
TRUE_PLAYER_SKILL = 1300.0
LABEL_NOISE = 100.0
EXPLORATION_WINDOW = 15
SEED = 2026


def build_pool(rng: random.Random) -> list[dict[str, float]]:
    pool = []
    for _ in range(POOL_SIZE):
        true_rating = rng.uniform(700, 1500)
        pool.append(
            {
                "true": true_rating,
                "model": true_rating + rng.gauss(0, LABEL_NOISE),
                "attempts": 0,
            }
        )
    return pool


def simulate() -> None:
    rng = random.Random(SEED)
    pool = build_pool(rng)
    player_model = 1200.0
    blocks: list[dict[str, float]] = []
    block_success: list[int] = []
    block_total = 0

    for attempt in range(1, ATTEMPTS + 1):
        target = target_rating(player_model)
        ranked = sorted(pool, key=lambda p: abs(p["model"] - target))
        candidate = ranked[rng.randrange(0, min(EXPLORATION_WINDOW, len(ranked)))]
        probability = expected_score(TRUE_PLAYER_SKILL, candidate["true"])
        solved = rng.random() < probability

        player_model, _ = update_player_rating(
            player_model, candidate["model"], solved=solved, hints_used=0
        )
        candidate["model"], _ = update_puzzle_rating(
            candidate["model"], player_model, solved=solved
        )
        candidate["attempts"] += 1

        block_success.append(1 if solved else 0)
        block_total += 1
        if block_total == 100:
            blocks.append(
                {
                    "attempts": attempt,
                    "success": sum(block_success) / len(block_success),
                    "player_model": player_model,
                }
            )
            block_success = []
            block_total = 0

    errors = [abs(p["model"] - p["true"]) for p in pool if p["attempts"] >= 3]
    in_band = sum(1 for block in blocks if 0.62 <= block["success"] <= 0.78)
    print(f"true player skill      : {TRUE_PLAYER_SKILL:.0f}")
    print(f"final player estimate  : {player_model:.1f}")
    print(f"player estimate error  : {abs(player_model - TRUE_PLAYER_SKILL):.1f}")
    print(f"puzzle calibration MAE : {statistics.mean(errors):.1f} (n={len(errors)})")
    print(f"blocks inside 62-78%   : {in_band}/{len(blocks)}")
    print()
    print("| 尝试次数 | 该段实际成功率 | 模型玩家评分 |")
    print("| --- | --- | --- |")
    for block in blocks:
        print(f"| {block['attempts']} | {block['success']:.1%} | {block['player_model']:.0f} |")


def baseline() -> None:
    """Fixed-difficulty product: everyone gets difficulty 50 (rating 1096)."""
    fixed_rating = 700 + (50 - 1) * (800 / 99)
    print()
    print("| 玩家真实水平 | 固定难度 50 的成功率 | 自适应目标 |")
    print("| --- | --- | --- |")
    for skill in (1000, 1200, 1300, 1600):
        print(
            f"| {skill} | {expected_score(skill, fixed_rating):.0%} | 70% |"
        )


if __name__ == "__main__":
    simulate()
    baseline()
