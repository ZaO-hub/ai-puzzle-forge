"""Adaptive difficulty engine.

The system uses an Elo-style latent model shared by players and puzzles:

* every player has a skill rating (default 1200),
* every puzzle has a difficulty rating derived from its 1-100 difficulty score,
* the probability that a player solves a puzzle is
  ``P = 1 / (1 + 10 ** ((puzzle_rating - player_rating) / 400))``.

After each attempt both ratings move by ``K * (actual - expected)``. Puzzle
ratings therefore self-calibrate: a puzzle that is solved far more often than
predicted becomes "easier" in the model, and the generator's difficulty labels
drift towards measured reality.

Selection targets success probability 0.7 (the centre of the flow channel),
which corresponds to a target puzzle rating of ``player_rating - 147``.
"""

from __future__ import annotations

import math

from .utils import clamp

DEFAULT_RATING = 1200.0
MIN_RATING = 400.0
MAX_RATING = 2400.0
PLAYER_K = 32.0
PUZZLE_K = 6.0
TARGET_SUCCESS = 0.70


def difficulty_to_rating(score: int | float) -> float:
    """Map a human facing difficulty score (1-100) to an Elo rating (700-1500)."""
    score = clamp(float(score), 1.0, 100.0)
    return round(700.0 + (score - 1.0) * (800.0 / 99.0), 1)


def rating_to_difficulty(rating: float) -> int:
    return int(round(clamp((rating - 700.0) * (99.0 / 800.0) + 1.0, 1.0, 100.0)))


def expected_score(player_rating: float, puzzle_rating: float) -> float:
    """Probability that the player solves the puzzle."""
    gap = clamp(puzzle_rating - player_rating, -1200.0, 1200.0)
    return 1.0 / (1.0 + 10.0 ** (gap / 400.0))


def target_rating(player_rating: float, target_success: float = TARGET_SUCCESS) -> float:
    p = clamp(target_success, 0.05, 0.95)
    offset = 400.0 * math.log10((1.0 - p) / p)  # negative for p > 0.5
    return clamp(player_rating + offset, MIN_RATING, MAX_RATING)


def hint_penalty(hints_used: int) -> float:
    """Score penalty: hint 1 costs 20 %, hint 2 +35 %, hint 3 +45 %."""
    table = (0.0, 0.20, 0.35, 0.45)
    return table[int(clamp(hints_used, 0, 3))]


def estimate_seconds(difficulty: int) -> int:
    return int(clamp(45 + 2.4 * difficulty, 45, 600))


def attempt_score(
    *, solved: bool, hints_used: int, time_spent: float, estimated_seconds: float
) -> float:
    if not solved:
        return 0.0
    score = 100.0 * (1.0 - hint_penalty(hints_used))
    if estimated_seconds > 0 and time_spent > estimated_seconds * 2:
        over = min(1.0, (time_spent - estimated_seconds * 2) / (estimated_seconds * 4))
        score *= 1.0 - 0.15 * over
    return round(clamp(score, 0.0, 100.0), 1)


def update_player_rating(
    player_rating: float, puzzle_rating: float, *, solved: bool, hints_used: int = 0
) -> tuple[float, float]:
    """Return ``(new_rating, delta)`` for the player."""
    expected = expected_score(player_rating, puzzle_rating)
    actual = 1.0 if solved else 0.0
    k = PLAYER_K * (1.0 - 0.15 * int(clamp(hints_used, 0, 3)))
    delta = k * (actual - expected)
    return round(clamp(player_rating + delta, MIN_RATING, MAX_RATING), 1), round(delta, 1)


def update_puzzle_rating(
    puzzle_rating: float, player_rating: float, *, solved: bool
) -> tuple[float, float]:
    """Return ``(new_rating, delta)`` for the puzzle after one attempt.

    A puzzle solved more often than predicted gets a *lower* rating.
    """
    expected = expected_score(player_rating, puzzle_rating)
    observed = 1.0 if solved else 0.0
    delta = -PUZZLE_K * (observed - expected)
    return round(clamp(puzzle_rating + delta, MIN_RATING, MAX_RATING), 1), round(delta, 1)


def confidence(attempts: int) -> float:
    return round(clamp(1.0 - math.exp(-max(0, attempts) / 40.0), 0.0, 1.0), 3)


def rank_label(rating: float) -> str:
    if rating < 1000:
        return "青铜"
    if rating < 1120:
        return "白银"
    if rating < 1240:
        return "黄金"
    if rating < 1360:
        return "铂金"
    if rating < 1480:
        return "钻石"
    return "大师"


def difficulty_band(rating: float, half_width: int = 22) -> tuple[int, int]:
    center = rating_to_difficulty(rating)
    return int(clamp(center - half_width, 1, 100)), int(clamp(center + half_width, 1, 100))


def success_curve(player_rating: float, scores: list[int] | None = None) -> list[dict[str, float]]:
    """Predicted success probability across the difficulty ladder."""
    scores = scores or [10, 25, 40, 55, 70, 85, 100]
    return [
        {
            "difficulty": score,
            "rating": difficulty_to_rating(score),
            "expected_success": round(expected_score(player_rating, difficulty_to_rating(score)), 3),
        }
        for score in scores
    ]
