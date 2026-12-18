"""Demo content seeding.

A fresh database has no puzzles, and a cold-start session would have to
generate everything on demand (slow first impression). ``seed`` fills the
catalogue with a spread of types and difficulties using the same pipeline as
production, so the content is indistinguishable from live generation.
"""

from __future__ import annotations

import logging

from .container import Container
from .schemas import PuzzleGenerateRequest
from .generator import THEME_NAMES

log = logging.getLogger("puzzleforge.seed")

TYPES = ("pattern", "cipher", "logic_order", "riddle", "wordplay", "observation", "combination", "sequence")


def seed_puzzles(container: Container, count: int = 12, *, difficulty_min: int = 12,
                 difficulty_max: int = 88) -> list[str]:
    created: list[str] = []
    for index in range(count):
        difficulty = int(
            difficulty_min + (difficulty_max - difficulty_min) * (index / max(1, count - 1))
        )
        payload = PuzzleGenerateRequest(
            theme=THEME_NAMES[index % len(THEME_NAMES)],
            puzzle_type=TYPES[index % len(TYPES)],
            difficulty=difficulty,
            tags=["seed"],
        )
        outcome = container.generator.generate(payload)
        created.append(outcome.doc["_id"])
        log.info(
            "seeded puzzle %s type=%s difficulty=%s source=%s",
            outcome.doc["_id"],
            outcome.doc["type"],
            outcome.doc["difficulty"],
            outcome.source,
        )
    return created
