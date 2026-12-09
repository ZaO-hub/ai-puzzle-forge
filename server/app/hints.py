"""Tiered hint delivery.

Hints are authored together with the puzzle (LLM or forge) and served from
storage, so the hint path is fast, deterministic and free of extra LLM cost.
The service enforces escalation and accounting: each level can be unlocked
once per session, and the accumulated penalty feeds the attempt score.
"""

from __future__ import annotations

from dataclasses import dataclass
from typing import Any

from .errors import Conflict, NotFound
from .schemas import Hint


@dataclass
class HintDelivery:
    hint: Hint
    total_penalty: float
    used_levels: list[int]


def puzzle_hints(puzzle: dict[str, Any]) -> list[Hint]:
    return [Hint.model_validate(h) for h in puzzle.get("hints", [])]


def deliver(
    puzzle: dict[str, Any], used_levels: list[int], requested_level: int | None = None
) -> HintDelivery:
    hints = {h.level: h for h in puzzle_hints(puzzle)}
    if not hints:
        raise NotFound("this puzzle has no hints")
    used = sorted(set(used_levels))

    if requested_level is not None:
        if requested_level in used:
            raise Conflict(f"hint level {requested_level} already unlocked")
        hint = hints.get(requested_level)
        if hint is None:
            raise NotFound(f"hint level {requested_level} does not exist")
    else:
        candidates = [lvl for lvl in sorted(hints) if lvl not in used]
        if not candidates:
            raise Conflict("all hint levels have been used for this puzzle")
        hint = hints[candidates[0]]

    new_used = sorted(set(used + [hint.level]))
    total = round(sum(hints[lvl].penalty for lvl in new_used), 3)
    return HintDelivery(hint=hint, total_penalty=total, used_levels=new_used)
