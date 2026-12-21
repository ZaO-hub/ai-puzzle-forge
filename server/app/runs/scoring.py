"""Run scoring, adaptive difficulty and ending rules.

All formulas follow docs/work-packages/00-shared-contracts.md (§2–§4) and the
pseudo-code in docs/work-packages/M3-backend-runs.md. The module is pure (no
storage access) so every rule can be unit-tested without FastAPI.
"""

from __future__ import annotations

import math
from decimal import Decimal, ROUND_HALF_UP
from typing import Any

from ..utils import clamp

# DayScore weights (contract §3; restored to the original 2026-12-21 values).
WEIGHT_COMPLETION = 0.35
WEIGHT_SPEED = 0.25
WEIGHT_HINT = 0.15
WEIGHT_MISTAKE = 0.15
WEIGHT_INVESTIGATION = 0.10

DEFAULT_EXPECTED_SECONDS = 300
LIVES_START = 3
SKILL_START = 1200.0
SKILL_MIN = 800.0
SKILL_MAX = 1600.0
SKILL_STEP = 32.0
CYCLE_THRESHOLD = 60.0

SURVEY_DELTA = {"easy": 1, "ok": 0, "hard": -1}


def round_half_up(value: float, digits: int = 0) -> float:
    """四舍五入 (ROUND_HALF_UP), unlike Python's banker's rounding."""
    quantum = Decimal("1") if digits == 0 else Decimal("1").scaleb(-digits)
    return float(Decimal(str(float(value))).quantize(quantum, rounding=ROUND_HALF_UP))


def round1(value: float) -> float:
    return round_half_up(value, 1)


def round_int(value: float) -> int:
    return int(round_half_up(value, 0))


def expected_seconds_of(script: dict[str, Any] | None) -> int:
    raw = (script or {}).get("estimated_seconds")
    try:
        expected = int(raw)
    except (TypeError, ValueError):
        expected = 0
    return expected if expected > 0 else DEFAULT_EXPECTED_SECONDS


def compute_components(metrics: Any, expected_seconds: int) -> dict[str, float]:
    """Return the five DayScore components from a validated metrics object."""
    expected = max(1, int(expected_seconds or DEFAULT_EXPECTED_SECONDS))
    total = max(1, int(metrics.puzzle_total))
    completion = clamp(int(metrics.puzzle_solved) / total, 0.0, 1.0)
    duration = max(0.0, float(metrics.duration_seconds))
    speed = clamp(1.0 - max(0.0, duration - expected) / (2.0 * expected), 0.0, 1.0)
    hint = clamp(1.0 - 0.15 * int(metrics.hint_levels_used), 0.3, 1.0)
    mistake = clamp(1.0 - 0.08 * int(metrics.wrong_attempts), 0.3, 1.0)
    investigations_total = int(metrics.investigations_total)
    if investigations_total <= 0:
        investigation = 1.0
    else:
        investigation = clamp(int(metrics.investigations_done) / investigations_total, 0.0, 1.0)
    return {
        "completion": completion,
        "speed": speed,
        "hint": hint,
        "mistake": mistake,
        "investigation": investigation,
    }


def score_from_components(components: dict[str, float]) -> float:
    raw = 100.0 * (
        WEIGHT_COMPLETION * components["completion"]
        + WEIGHT_SPEED * components["speed"]
        + WEIGHT_HINT * components["hint"]
        + WEIGHT_MISTAKE * components["mistake"]
        + WEIGHT_INVESTIGATION * components["investigation"]
    )
    return round1(raw)


def compute_day_score(metrics: Any, expected_seconds: int) -> tuple[float, dict[str, float]]:
    components = compute_components(metrics, expected_seconds)
    return score_from_components(components), components


def cycle_of_day(day: int) -> int:
    """Cycle number shown in RunState: 1..3, and 4 from day 16."""
    return 4 if day > 15 else (day - 1) // 5 + 1


def cycle_range(day: int) -> tuple[int, int]:
    if day <= 5:
        return 1, 3
    if day <= 10:
        return 2, 4
    if day <= 15:
        return 3, 5
    return 4, 6


def nearest_tier(value: float) -> int:
    """nearest_tier(x) = clamp(round((x - 1000) / 100) + 1, 1, 6)."""
    return int(clamp(round_int((value - 1000.0) / 100.0) + 1, 1, 6))


def update_skill_rating(skill: float, score: float, tier: int) -> float:
    difficulty = 1000.0 + (int(tier) - 1) * 100.0
    expected = 1.0 / (1.0 + 10.0 ** ((difficulty - float(skill)) / 400.0))
    return float(clamp(float(skill) + SKILL_STEP * (float(score) / 100.0 - expected), SKILL_MIN, SKILL_MAX))


def compute_next_tier(skill: float, current_tier: int, next_day: int, survey: str | None) -> int:
    """Next-day tier for days 1..15 (contract §4 / M3 §4.4)."""
    low, high = cycle_range(next_day)
    target = nearest_tier(float(skill) - 147.0)

    if next_day in (6, 11):
        behaviour = target
    else:
        behaviour = int(clamp(target, int(current_tier) - 1, int(current_tier) + 1))
    behaviour = int(clamp(behaviour, low, high))

    if survey in SURVEY_DELTA:
        survey_tier = int(clamp(int(current_tier) + SURVEY_DELTA[survey], low, high))
        behaviour = round_int((behaviour + survey_tier) / 2.0)
    return int(clamp(behaviour, low, high))


def fog_next_tier(base_tier: int, next_day: int) -> int:
    """Day 16+ fog tide: base_tier + floor((next_day - 15) * 0.2), capped at 6."""
    return int(clamp(int(base_tier) + int(math.floor((int(next_day) - 15) * 0.2)), 1, 6))


def cycle_average(scores: list[float]) -> float:
    if not scores:
        return 0.0
    return round1(sum(float(s) for s in scores) / len(scores))


def ending_id_for(cycles_passed: int) -> str:
    """0→end_1, 1→end_2, 2→end_3, 3+→end_4 (contract §2)."""
    count = int(clamp(int(cycles_passed), 0, 3))
    return f"end_{count + 1}"
