"""Session orchestration: level composition, answer submission, hint economy."""

from __future__ import annotations

import logging
import random
import threading
from typing import Any

from . import coach, hints
from .config import Settings
from .difficulty import (
    attempt_score,
    expected_score,
    rating_to_difficulty,
    update_player_rating,
    update_puzzle_rating,
)
from .errors import Conflict, NotFound, ValidationFailed
from .generator import DEFAULT_THEME, PuzzleGenerator
from .llm import LLMGateway
from .players import PlayerService
from .recommend import Recommender
from .schemas import (
    AnswerSubmission,
    AttemptResult,
    HintRequest,
    HintResponse,
    PuzzleGenerateRequest,
    SessionCreateRequest,
)
from .serializers import to_public
from .storage import Store
from .utils import clamp, new_id, utcnow
from .verification import is_correct

log = logging.getLogger("puzzleforge.sessions")


class SessionService:
    COLLECTION = "sessions"
    ATTEMPTS = "attempts"

    def __init__(
        self,
        settings: Settings,
        store: Store,
        players: PlayerService,
        recommender: Recommender,
        generator: PuzzleGenerator,
        llm: LLMGateway,
    ) -> None:
        self._settings = settings
        self._store = store
        self._players = players
        self._recommender = recommender
        self._generator = generator
        self._llm = llm
        self._lock = threading.RLock()

    # ------------------------------------------------------------------ start
    def start(self, req: SessionCreateRequest) -> tuple[dict[str, Any], list[dict[str, Any]]]:
        player = self._players.get_or_create(req.player_id)
        target = self._recommender.target_rating(float(player["rating"]), req.difficulty_offset)
        theme = req.theme if req.theme else None

        pool = self._store.find("puzzles", {"status": "active"}, sort=("created_at", -1), limit=300)
        if theme:
            themed = [p for p in pool if p.get("theme") == theme]
            pool = themed or pool
        exclude = set() if req.mode == "practice" else set(player.get("recent_puzzle_ids") or [])

        picks = self._recommender.score_candidates(
            player=player, candidates=pool, target=target, exclude_ids=exclude, limit=req.size
        )
        selected = [p.puzzle for p in picks]

        if len(selected) < req.size:
            selected.extend(
                self._generate_missing(
                    player=player,
                    theme=theme or DEFAULT_THEME,
                    target=target,
                    needed=req.size - len(selected),
                    selected=selected,
                )
            )

        if req.mode == "story":
            selected.sort(key=lambda p: float(p.get("rating") or 1200))

        now = utcnow()
        session = {
            "_id": new_id("sess"),
            "player_id": req.player_id,
            "mode": req.mode,
            "status": "active",
            "puzzle_ids": [p["_id"] for p in selected],
            "current_index": 0,
            "target_rating": round(target, 1),
            "theme": theme,
            "answered": {},
            "hint_state": {},
            "created_at": now,
            "completed_at": None,
            "attempt_count": 0,
        }
        stored = self._store.insert(self.COLLECTION, session)
        log.info("session %s started for %s with %s puzzles", stored["_id"], req.player_id, len(selected))
        return stored, selected

    # ------------------------------------------------------------------ daily
    def start_daily(self, player_id: str, size: int = 5) -> tuple[dict[str, Any], list[dict[str, Any]]]:
        """A deterministic daily challenge: every player gets the same set on a
        given UTC day, derived from a date-seeded shuffle of the active pool."""
        player = self._players.get_or_create(player_id)
        target = self._recommender.target_rating(float(player["rating"]))
        date_seed = utcnow().date().isoformat()
        rng = random.Random(date_seed)

        pool = self._store.find("puzzles", {"status": "active"}, sort=("_id", 1), limit=1000)
        rng.shuffle(pool)
        selected = pool[: max(0, size)]
        # ensure a reasonably flat difficulty spread when the pool allows it
        selected = sorted(selected, key=lambda p: float(p.get("rating") or 1200))

        now = utcnow()
        session = {
            "_id": new_id("sess"),
            "player_id": player_id,
            "mode": "daily",
            "status": "active",
            "puzzle_ids": [p["_id"] for p in selected],
            "current_index": 0,
            "target_rating": round(target, 1),
            "theme": None,
            "answered": {},
            "hint_state": {},
            "created_at": now,
            "completed_at": None,
            "attempt_count": 0,
            "seed": date_seed,
        }
        stored = self._store.insert(self.COLLECTION, session)
        log.info("daily session %s started for %s (%s puzzles, seed=%s)", stored["_id"], player_id, len(selected), date_seed)
        return stored, selected

    def _generate_missing(
        self,
        *,
        player: dict[str, Any],
        theme: str,
        target: float,
        needed: int,
        selected: list[dict[str, Any]],
    ) -> list[dict[str, Any]]:
        base = rating_to_difficulty(target)
        created: list[dict[str, Any]] = []
        for index in range(needed):
            spread = (index - (needed - 1) / 2) * 6
            difficulty = int(clamp(base + spread, 1, 100))
            req = PuzzleGenerateRequest(
                theme=theme,
                difficulty=difficulty,
                player_id=player["_id"],
                avoid_titles=[p["title"] for p in selected + created],
            )
            created.append(self._generator.generate(req).doc)
        return created

    # -------------------------------------------------------------------- get
    def get(self, session_id: str) -> tuple[dict[str, Any], list[dict[str, Any]]]:
        session = self._store.get(self.COLLECTION, session_id)
        if not session:
            raise NotFound(f"session {session_id} not found")
        puzzles = self._load_puzzles(session["puzzle_ids"])
        return session, puzzles

    def _load_puzzles(self, ids: list[str]) -> list[dict[str, Any]]:
        docs = [self._store.get("puzzles", pid) for pid in ids]
        return [d for d in docs if d]

    # ----------------------------------------------------------------- submit
    def submit(self, session_id: str, submission: AnswerSubmission) -> AttemptResult:
        with self._lock:
            session = self._store.get(self.COLLECTION, session_id)
            if not session:
                raise NotFound(f"session {session_id} not found")
            if session.get("status") != "active":
                raise Conflict("session is already completed")

            puzzle_id = submission.puzzle_id
            if puzzle_id not in session.get("puzzle_ids", []):
                raise ValidationFailed("puzzle does not belong to this session")
            if (session.get("answered") or {}).get(puzzle_id, {}).get("correct"):
                raise Conflict("puzzle already solved in this session")

            puzzle = self._store.get("puzzles", puzzle_id)
            if not puzzle:
                raise NotFound(f"puzzle {puzzle_id} not found")
            player = self._players.get_or_create(session["player_id"])

            hint_levels = list(((session.get("hint_state") or {}).get(puzzle_id) or {}).get("levels") or [])
            hints_used = max(len(hint_levels), int(submission.hints_used))
            hints_used = int(clamp(hints_used, 0, 3))

            correct = is_correct(puzzle, submission.answer)
            player_before = float(player.get("rating", 1200))
            puzzle_before = float(puzzle.get("rating", 1200))
            expected = expected_score(player_before, puzzle_before)

            rating_after, rating_delta = update_player_rating(
                player_before, puzzle_before, solved=correct, hints_used=hints_used
            )
            puzzle_after, _ = update_puzzle_rating(puzzle_before, player_before, solved=correct)

            score = attempt_score(
                solved=correct,
                hints_used=hints_used,
                time_spent=submission.time_spent_seconds,
                estimated_seconds=float(puzzle.get("estimated_seconds") or 180),
            )

            stats = dict(puzzle.get("stats") or {})
            stats["attempts"] = int(stats.get("attempts", 0)) + 1
            stats["solves"] = int(stats.get("solves", 0)) + (1 if correct else 0)
            stats["total_seconds"] = float(stats.get("total_seconds", 0.0)) + float(submission.time_spent_seconds)
            stats["hint_attempts"] = int(stats.get("hint_attempts", 0)) + (1 if hints_used else 0)
            self._store.update("puzzles", puzzle_id, {"rating": puzzle_after, "stats": stats})

            updated_player = self._players.record_attempt(
                player,
                puzzle,
                solved=correct,
                rating_after=rating_after,
                seconds=submission.time_spent_seconds,
                hints_used=hints_used,
            )

            now = utcnow()
            attempt = {
                "_id": new_id("at"),
                "session_id": session_id,
                "player_id": session["player_id"],
                "puzzle_id": puzzle_id,
                "puzzle_type": puzzle.get("type"),
                "answer": submission.answer[:200],
                "correct": correct,
                "score": score,
                "hints_used": hints_used,
                "time_spent_seconds": float(submission.time_spent_seconds),
                "player_rating_before": player_before,
                "player_rating_after": rating_after,
                "puzzle_rating_before": puzzle_before,
                "puzzle_rating_after": puzzle_after,
                "expected_success": round(expected, 4),
                "created_at": now,
            }
            self._store.insert(self.ATTEMPTS, attempt)

            answered = dict(session.get("answered") or {})
            if correct:
                answered[puzzle_id] = {"correct": True, "attempt_id": attempt["_id"], "at": now}
            else:
                answered[puzzle_id] = {
                    "correct": False,
                    "attempts": int(answered.get(puzzle_id, {}).get("attempts", 0)) + 1,
                    "attempt_id": attempt["_id"],
                    "at": now,
                }

            next_puzzle = self._next_puzzle(session, answered)
            status = "completed" if next_puzzle is None else "active"
            current_index = (
                session["puzzle_ids"].index(next_puzzle["_id"])
                if next_puzzle is not None
                else len(session["puzzle_ids"])
            )
            self._store.update(
                self.COLLECTION,
                session_id,
                {
                    "answered": answered,
                    "status": status,
                    "current_index": current_index,
                    "attempt_count": int(session.get("attempt_count", 0)) + 1,
                    "completed_at": now if status == "completed" else None,
                },
            )

            if correct:
                feedback = f"{coach.praise(puzzle_id)} {coach.explain(puzzle)}"
                explanation: str | None = coach.explain(puzzle)
            else:
                feedback = coach.wrong_answer_feedback(
                    puzzle=puzzle,
                    player_answer=submission.answer,
                    time_spent=submission.time_spent_seconds,
                    hints_used=hints_used,
                    llm=self._llm,
                )
                explanation = None

            return AttemptResult(
                attempt_id=attempt["_id"],
                puzzle_id=puzzle_id,
                correct=correct,
                feedback=feedback,
                score=score,
                hints_used=hints_used,
                time_spent_seconds=float(submission.time_spent_seconds),
                rating_before=player_before,
                rating_after=rating_after,
                rating_delta=rating_delta,
                streak=int(updated_player.get("streak", 0)),
                explanation=explanation,
                next_puzzle=to_public(next_puzzle) if next_puzzle else None,
                session_complete=status == "completed",
            )

    def _next_puzzle(
        self, session: dict[str, Any], answered: dict[str, Any]
    ) -> dict[str, Any] | None:
        for pid in session.get("puzzle_ids", []):
            if (answered.get(pid) or {}).get("correct"):
                continue
            puzzle = self._store.get("puzzles", pid)
            if puzzle:
                return puzzle
        return None

    # ------------------------------------------------------------------- hint
    def request_hint(self, session_id: str, req: HintRequest) -> HintResponse:
        with self._lock:
            session = self._store.get(self.COLLECTION, session_id)
            if not session:
                raise NotFound(f"session {session_id} not found")
            if session.get("status") != "active":
                raise Conflict("session is already completed")
            if req.puzzle_id not in session.get("puzzle_ids", []):
                raise ValidationFailed("puzzle does not belong to this session")
            puzzle = self._store.get("puzzles", req.puzzle_id)
            if not puzzle:
                raise NotFound(f"puzzle {req.puzzle_id} not found")

            hint_state = dict(session.get("hint_state") or {})
            used = list((hint_state.get(req.puzzle_id) or {}).get("levels") or [])
            delivery = hints.deliver(puzzle, used, req.level)

            hint_state[req.puzzle_id] = {
                "levels": delivery.used_levels,
                "penalty": delivery.total_penalty,
            }
            stats = dict(puzzle.get("stats") or {})
            stats["hint_attempts"] = int(stats.get("hint_attempts", 0)) + 1
            self._store.update("puzzles", req.puzzle_id, {"stats": stats})
            self._store.update(self.COLLECTION, session_id, {"hint_state": hint_state})

            return HintResponse(
                puzzle_id=req.puzzle_id,
                level=delivery.hint.level,
                text=delivery.hint.text,
                penalty=delivery.hint.penalty,
                total_penalty=delivery.total_penalty,
                hints_used=len(delivery.used_levels),
                max_level=3,
            )
