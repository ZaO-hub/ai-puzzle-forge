"""Personalised puzzle recommendation.

A transparent scoring function instead of a black box, because content
recommendation in a small catalogue is dominated by three signals: difficulty
fit, tag affinity and novelty. The weighted sum is exposed in the API as a
human-readable ``reason`` so designers can audit why a puzzle was shown.

    score = 0.45 * difficulty_fit
          + 0.20 * tag_affinity
          + 0.20 * novelty
          + 0.10 * quality
          + 0.05 * freshness

Diversity is enforced greedily: a candidate of a type already picked is
penalised 15 %, which avoids five riddles in a row.
"""

from __future__ import annotations

import math
from dataclasses import dataclass
from datetime import timedelta
from typing import Any, Iterable

from .difficulty import difficulty_band, expected_score
from .utils import clamp, utcnow

SIGMA = 170.0


@dataclass
class ScoredPuzzle:
    puzzle: dict[str, Any]
    score: float
    reason: str


class Recommender:
    def target_rating(self, player_rating: float, offset: int = 0) -> float:
        from .difficulty import target_rating

        return target_rating(player_rating) + float(offset)

    def score_candidates(
        self,
        *,
        player: dict[str, Any],
        candidates: Iterable[dict[str, Any]],
        target: float,
        exclude_ids: set[str] | None = None,
        limit: int = 5,
    ) -> list[ScoredPuzzle]:
        exclude = exclude_ids or set()
        recent = set(player.get("recent_puzzle_ids") or [])
        tag_stats = player.get("tag_stats") or {}
        player_rating = float(player.get("rating", 1200))
        now = utcnow()
        ranked: list[ScoredPuzzle] = []

        for puzzle in candidates:
            pid = puzzle["_id"]
            if pid in exclude or puzzle.get("status") != "active":
                continue
            rating = float(puzzle.get("rating") or 1200)
            fit = math.exp(-((rating - target) ** 2) / (2 * SIGMA**2))
            affinity = self._tag_affinity(tag_stats, puzzle.get("tags") or [])
            if pid in recent:
                novelty = 0.05
            else:
                novelty = 1.0
            stats = puzzle.get("stats") or {}
            attempts = int(stats.get("attempts", 0))
            quality = float(stats.get("quality_sum", 0.0)) / max(1, int(stats.get("quality_count", 0)))
            quality_signal = clamp(quality / 5.0, 0.0, 1.0) if quality else 0.5
            created = puzzle.get("created_at")
            fresh = 1.0 if created and (now - _aware(created)).days <= 14 else 0.4
            popularity = 1.0 if attempts == 0 else clamp(math.log1p(attempts) / math.log1p(30), 0.2, 1.0)

            score = (
                0.45 * fit
                + 0.20 * affinity
                + 0.20 * novelty
                + 0.10 * quality_signal
                + 0.05 * fresh
            ) + 0.03 * popularity
            ranked.append(
                ScoredPuzzle(
                    puzzle=puzzle,
                    score=round(score, 4),
                    reason=self._reason(
                        fit, affinity, novelty, quality_signal, puzzle, player_rating, target
                    ),
                )
            )

        ranked.sort(key=lambda item: item.score, reverse=True)

        picked: list[ScoredPuzzle] = []
        used_types: dict[str, int] = {}
        pool = ranked[: max(limit * 4, 20)]
        while pool and len(picked) < limit:
            best_index, best_value = 0, -1.0
            for idx, candidate in enumerate(pool):
                penalty = 0.15 * used_types.get(candidate.puzzle.get("type", ""), 0)
                value = candidate.score - penalty
                if value > best_value:
                    best_index, best_value = idx, value
            chosen = pool.pop(best_index)
            picked.append(chosen)
            ptype = chosen.puzzle.get("type", "")
            used_types[ptype] = used_types.get(ptype, 0) + 1
        return picked

    # ---------------------------------------------------------------- helpers
    def _tag_affinity(self, tag_stats: dict[str, Any], tags: list[str]) -> float:
        if not tags:
            return 0.5
        values = []
        for tag in tags:
            bucket = tag_stats.get(tag)
            if not bucket or not bucket.get("attempts"):
                values.append(0.5)
                continue
            attempts = int(bucket["attempts"])
            rate = int(bucket.get("solves", 0)) / attempts
            weight = clamp(attempts / 6.0, 0.15, 1.0)
            values.append(0.5 + (rate - 0.5) * weight)
        return clamp(sum(values) / len(values), 0.0, 1.0)

    def _reason(
        self,
        fit: float,
        affinity: float,
        novelty: float,
        quality: float,
        puzzle: dict[str, Any],
        player_rating: float,
        target: float,
    ) -> str:
        probability = expected_score(player_rating, float(puzzle.get("rating") or 1200))
        if fit > 0.8:
            return f"难度贴合你当前水平，预计成功率 {probability:.0%}"
        if affinity > 0.65:
            return "与你擅长的题材高度相关"
        if novelty >= 1.0 and int((puzzle.get("stats") or {}).get("attempts", 0)) == 0:
            return "全新内容，还没有其他玩家挑战过"
        if quality > 0.8:
            return "社区评价很高的一道谜题"
        low, high = difficulty_band(target)
        return f"用于补齐 {low}-{high} 难度区间的练习"


def _aware(value: Any):
    from datetime import datetime, timezone

    if isinstance(value, datetime):
        return value if value.tzinfo else value.replace(tzinfo=timezone.utc)
    return utcnow() - timedelta(days=3650)
