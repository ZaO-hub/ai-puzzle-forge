"""Server-side answer verification.

Never trust the client: the answer never leaves the server except through the
admin reveal endpoint, and every submission is checked here.
"""

from __future__ import annotations

from typing import Any

from .utils import normalize_answer


def accepted_answers(puzzle: dict[str, Any]) -> list[str]:
    values = [puzzle.get("answer", "")]
    values.extend(puzzle.get("answer_aliases") or [])
    return [str(v) for v in values if str(v).strip()]


def is_correct(puzzle: dict[str, Any], submitted: str) -> bool:
    candidate = normalize_answer(submitted)
    if not candidate:
        return False
    for answer in accepted_answers(puzzle):
        if candidate == normalize_answer(answer):
            return True
    return False
