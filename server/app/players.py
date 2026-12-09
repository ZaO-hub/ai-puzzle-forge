"""Player profiles and skill progression."""

from __future__ import annotations

from typing import Any

from .difficulty import DEFAULT_RATING, confidence, rank_label
from .schemas import PlayerProfile
from .storage import Store
from .utils import clamp, utcnow

MAX_RECENT = 60


class PlayerService:
    COLLECTION = "players"

    def __init__(self, store: Store) -> None:
        self._store = store

    def get_or_create(self, player_id: str) -> dict[str, Any]:
        doc = self._store.get(self.COLLECTION, player_id)
        if doc:
            return doc
        now = utcnow()
        doc = {
            "_id": player_id,
            "rating": DEFAULT_RATING,
            "attempts": 0,
            "solved": 0,
            "streak": 0,
            "best_streak": 0,
            "total_seconds": 0.0,
            "tag_stats": {},
            "recent_puzzle_ids": [],
            "created_at": now,
            "updated_at": now,
        }
        return self._store.insert(self.COLLECTION, doc)

    def record_attempt(
        self,
        player: dict[str, Any],
        puzzle: dict[str, Any],
        *,
        solved: bool,
        rating_after: float,
        seconds: float,
        hints_used: int,
    ) -> dict[str, Any]:
        tag_stats = dict(player.get("tag_stats") or {})
        for tag in puzzle.get("tags") or []:
            bucket = dict(tag_stats.get(tag) or {"attempts": 0, "solves": 0})
            bucket["attempts"] += 1
            bucket["solves"] += 1 if solved else 0
            tag_stats[tag] = bucket

        recent = [puzzle["_id"]] + [pid for pid in player.get("recent_puzzle_ids", []) if pid != puzzle["_id"]]
        streak = int(player.get("streak", 0)) + 1 if solved else 0
        patch = {
            "rating": rating_after,
            "attempts": int(player.get("attempts", 0)) + 1,
            "solved": int(player.get("solved", 0)) + (1 if solved else 0),
            "streak": streak,
            "best_streak": max(int(player.get("best_streak", 0)), streak),
            "total_seconds": float(player.get("total_seconds", 0.0)) + float(seconds),
            "tag_stats": tag_stats,
            "recent_puzzle_ids": recent[:MAX_RECENT],
            "updated_at": utcnow(),
        }
        return self._store.update(self.COLLECTION, player["_id"], patch) or player

    def profile(self, player_id: str) -> PlayerProfile:
        player = self.get_or_create(player_id)
        attempts = int(player.get("attempts", 0))
        solved = int(player.get("solved", 0))
        rating = float(player.get("rating", DEFAULT_RATING))
        return PlayerProfile(
            player_id=player_id,
            rating=round(rating, 1),
            confidence=confidence(attempts),
            attempts=attempts,
            solved=solved,
            solve_rate=round(solved / attempts, 3) if attempts else 0.0,
            streak=int(player.get("streak", 0)),
            best_streak=int(player.get("best_streak", 0)),
            avg_seconds=round(float(player.get("total_seconds", 0.0)) / attempts, 1) if attempts else 0.0,
            preferred_tags=self._preferred_tags(player),
            rank_label=rank_label(rating),
            created_at=player["created_at"],
            updated_at=player["updated_at"],
        )

    def _preferred_tags(self, player: dict[str, Any], limit: int = 3) -> list[str]:
        stats = player.get("tag_stats") or {}
        scored: list[tuple[str, float]] = []
        for tag, bucket in stats.items():
            attempts = int(bucket.get("attempts", 0))
            if attempts == 0:
                continue
            rate = int(bucket.get("solves", 0)) / attempts
            scored.append((tag, rate * clamp(attempts / 5.0, 0.2, 1.0)))
        scored.sort(key=lambda item: item[1], reverse=True)
        return [tag for tag, _ in scored[:limit]]
