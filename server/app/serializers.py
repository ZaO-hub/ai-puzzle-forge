"""Document -> API model serialisers.

The answer always stays server-side: ``PuzzlePublic`` has no answer field, so
accidental leaks are impossible by construction. Only the admin reveal
endpoint (``puzzle:admin`` scope) returns ``PuzzlePrivate``.
"""

from __future__ import annotations

from typing import Any

from .schemas import (
    Hint,
    PuzzlePrivate,
    PuzzlePublic,
    PuzzleStats,
    SessionPublic,
)


def puzzle_stats(doc: dict[str, Any]) -> PuzzleStats:
    stats = doc.get("stats") or {}
    attempts = int(stats.get("attempts", 0))
    solves = int(stats.get("solves", 0))
    quality_count = int(stats.get("quality_count", 0))
    return PuzzleStats(
        attempts=attempts,
        solves=solves,
        solve_rate=round(solves / attempts, 3) if attempts else 0.0,
        avg_seconds=round(float(stats.get("total_seconds", 0.0)) / attempts, 1) if attempts else 0.0,
        hint_rate=round(float(stats.get("hint_attempts", 0)) / attempts, 3) if attempts else 0.0,
        quality=round(float(stats.get("quality_sum", 0.0)) / quality_count, 2) if quality_count else 0.0,
    )


def to_public(doc: dict[str, Any]) -> PuzzlePublic:
    return PuzzlePublic(
        id=doc["_id"],
        title=doc["title"],
        narrative=doc["narrative"],
        type=doc["type"],
        difficulty=int(doc["difficulty"]),
        rating=float(doc["rating"]),
        diagram=str(doc.get("diagram") or ""),
        clues=list(doc.get("clues") or []),
        hints=[Hint.model_validate(h) for h in doc.get("hints") or []],
        tags=list(doc.get("tags") or []),
        locale=doc.get("locale", "zh-CN"),
        estimated_seconds=int(doc.get("estimated_seconds", 180)),
        source=doc.get("source", "offline"),
        model=doc.get("model"),
        created_at=doc["created_at"],
        stats=puzzle_stats(doc),
    )


def to_private(doc: dict[str, Any]) -> PuzzlePrivate:
    public = to_public(doc)
    return PuzzlePrivate(
        **public.model_dump(),
        answer=doc.get("answer", ""),
        answer_aliases=list(doc.get("answer_aliases") or []),
        solution_steps=list(doc.get("solution_steps") or []),
        prompt_version=doc.get("prompt_version"),
    )


def to_session(doc: dict[str, Any], puzzles: list[dict[str, Any]]) -> SessionPublic:
    return SessionPublic(
        id=doc["_id"],
        player_id=doc["player_id"],
        mode=doc.get("mode", "story"),
        status=doc.get("status", "active"),
        current_index=int(doc.get("current_index", 0)),
        puzzle_ids=list(doc.get("puzzle_ids") or []),
        puzzles=[to_public(p) for p in puzzles],
        target_rating=float(doc.get("target_rating", 1200)),
        created_at=doc["created_at"],
        completed_at=doc.get("completed_at"),
    )
