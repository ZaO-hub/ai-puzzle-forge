"""Real-time analytics and difficulty calibration reporting.

The service reads the same collections the gameplay writes, so dashboards are
always consistent with what players actually experienced. Heavy aggregation is
done in Python for the reference implementation; ``docs/03`` contains the
equivalent MongoDB aggregation pipelines used in production.
"""

from __future__ import annotations

import json
import threading
from collections import Counter, deque
from datetime import timedelta
from typing import Any

from .llm import LLMGateway
from .schemas import (
    CalibrationResponse,
    CalibrationRow,
    DailyPoint,
    EventBatch,
    EventBatchResponse,
    OverviewResponse,
    PuzzleAnalyticsResponse,
)
from .storage import Store
from .utils import percentile, utcnow

MAX_EVENT_BYTES = 4096


class AnalyticsService:
    EVENTS = "events"
    ATTEMPTS = "attempts"
    SESSIONS = "sessions"

    def __init__(self, store: Store, llm: LLMGateway) -> None:
        self._store = store
        self._llm = llm
        self._latencies: deque[float] = deque(maxlen=5000)
        self._lock = threading.Lock()

    # --------------------------------------------------------------- latency
    def record_latency(self, milliseconds: float) -> None:
        with self._lock:
            self._latencies.append(float(milliseconds))

    # ----------------------------------------------------------------- events
    def ingest(self, batch: EventBatch, *, source: str) -> EventBatchResponse:
        accepted = rejected = 0
        now = utcnow()
        for event in batch.events:
            payload_size = len(json.dumps(event.payload, ensure_ascii=False).encode("utf-8"))
            if payload_size > MAX_EVENT_BYTES or not event.name.strip():
                rejected += 1
                continue
            self._store.insert(
                self.EVENTS,
                {
                    "_id": f"ev_{now.timestamp():.6f}_{accepted}",
                    "name": event.name.strip(),
                    "player_id": event.player_id,
                    "session_id": event.session_id,
                    "puzzle_id": event.puzzle_id,
                    "run_id": event.run_id,
                    "day": event.day,
                    "cycle": event.cycle,
                    "payload": event.payload,
                    "client_ts": event.client_ts,
                    "server_ts": now,
                    "source": source,
                },
            )
            accepted += 1
        return EventBatchResponse(accepted=accepted, rejected=rejected)

    # --------------------------------------------------------------- overview
    def overview(self, days: int = 7) -> OverviewResponse:
        since = utcnow() - timedelta(days=days)
        attempts = [a for a in self._store.find(self.ATTEMPTS) if _after(a.get("created_at"), since)]
        sessions = [s for s in self._store.find(self.SESSIONS) if _after(s.get("created_at"), since)]
        puzzles = self._store.find("puzzles")
        solves = sum(1 for a in attempts if a.get("correct"))
        hint_attempts = sum(1 for a in attempts if int(a.get("hints_used") or 0) > 0)
        players = {a["player_id"] for a in attempts if a.get("player_id")}
        usage = self._llm.usage_summary()

        runs = self._store.find("runs")
        run_days = self._store.find("run_days")
        ending_distribution = {f"end_{i}": 0 for i in range(1, 5)}
        for run in runs:
            if run.get("status") == "ended" and run.get("ending_id") in ending_distribution:
                ending_distribution[run["ending_id"]] += 1
        cycle_results = [
            item
            for run in runs
            for item in (run.get("cycle_scores") or [])
            if isinstance(item, dict)
        ]
        passed_cycles = sum(1 for item in cycle_results if item.get("passed"))
        cycle_pass_rate = round(passed_cycles / len(cycle_results), 3) if cycle_results else 0.0
        avg_days_per_run = round(len(run_days) / len(runs), 1) if runs else 0.0

        return OverviewResponse(
            generated_puzzles=len(puzzles),
            active_puzzles=sum(1 for p in puzzles if p.get("status") == "active"),
            active_players=len(players),
            sessions=len(sessions),
            attempts=len(attempts),
            solve_rate=round(solves / len(attempts), 3) if attempts else 0.0,
            avg_attempt_seconds=round(
                sum(float(a.get("time_spent_seconds") or 0) for a in attempts) / len(attempts), 1
            )
            if attempts
            else 0.0,
            hint_rate=round(hint_attempts / len(attempts), 3) if attempts else 0.0,
            llm_calls=int(usage["calls"]),
            llm_cost_usd=float(usage["cost_usd"]),
            p95_latency_ms=float(self._p95_latency()),
            daily=self._daily(days),
            top_tags=self._top_tags(attempts, puzzles),
            runs_active=sum(1 for r in runs if r.get("status") == "active"),
            runs_ended=sum(1 for r in runs if r.get("status") == "ended"),
            ending_distribution=ending_distribution,
            cycle_pass_rate=cycle_pass_rate,
            avg_days_per_run=avg_days_per_run,
        )

    def _daily(self, days: int) -> list[DailyPoint]:
        now = utcnow()
        buckets: dict[str, dict[str, Any]] = {}
        for offset in range(days - 1, -1, -1):
            day = (now - timedelta(days=offset)).date().isoformat()
            buckets[day] = {"sessions": 0, "attempts": 0, "solves": 0, "players": set()}
        for session in self._store.find(self.SESSIONS):
            created = session.get("created_at")
            if created and created.date().isoformat() in buckets:
                buckets[created.date().isoformat()]["sessions"] += 1
        for attempt in self._store.find(self.ATTEMPTS):
            created = attempt.get("created_at")
            if not created:
                continue
            key = created.date().isoformat()
            if key not in buckets:
                continue
            buckets[key]["attempts"] += 1
            buckets[key]["solves"] += 1 if attempt.get("correct") else 0
            if attempt.get("player_id"):
                buckets[key]["players"].add(attempt["player_id"])
        return [
            DailyPoint(
                date=day,
                sessions=data["sessions"],
                attempts=data["attempts"],
                solves=data["solves"],
                players=len(data["players"]),
            )
            for day, data in buckets.items()
        ]

    def _top_tags(self, attempts: list[dict[str, Any]], puzzles: list[dict[str, Any]]) -> list[dict[str, Any]]:
        by_id = {p["_id"]: p for p in puzzles}
        counter: Counter[str] = Counter()
        for attempt in attempts:
            puzzle = by_id.get(attempt.get("puzzle_id"))
            for tag in (puzzle or {}).get("tags", []):
                counter[tag] += 1
        return [{"tag": tag, "attempts": count} for tag, count in counter.most_common(8)]

    def _p95_latency(self) -> float:
        with self._lock:
            values = list(self._latencies)
        return round(percentile(values, 0.95), 1)

    # --------------------------------------------------------- puzzle report
    def puzzle_report(self, puzzle_id: str) -> PuzzleAnalyticsResponse:
        puzzle = self._store.get("puzzles", puzzle_id)
        if not puzzle:
            from .errors import NotFound

            raise NotFound(f"puzzle {puzzle_id} not found")
        attempts = self._store.find(self.ATTEMPTS, {"puzzle_id": puzzle_id})
        total = len(attempts)
        solves = sum(1 for a in attempts if a.get("correct"))
        hints_used = sum(1 for a in attempts if int(a.get("hints_used") or 0) > 0)
        expected = (
            sum(float(a.get("expected_success") or 0) for a in attempts) / total if total else 0.0
        )
        observed = solves / total if total else 0.0
        stats = puzzle.get("stats") or {}
        quality_count = int(stats.get("quality_count", 0))
        return PuzzleAnalyticsResponse(
            puzzle_id=puzzle_id,
            attempts=total,
            solves=solves,
            solve_rate=round(observed, 3),
            avg_seconds=round(
                sum(float(a.get("time_spent_seconds") or 0) for a in attempts) / total, 1
            )
            if total
            else 0.0,
            hint_rate=round(hints_used / total, 3) if total else 0.0,
            expected_solve_rate=round(expected, 3),
            calibration_delta=round(observed - expected, 3),
            rating=float(puzzle.get("rating", 0)),
            difficulty=int(puzzle.get("difficulty", 0)),
            quality=round(float(stats.get("quality_sum", 0.0)) / quality_count, 2) if quality_count else 0.0,
        )

    # ------------------------------------------------------------ calibration
    def calibration(self, *, min_attempts: int = 3, limit: int = 20) -> CalibrationResponse:
        rows: list[CalibrationRow] = []
        attempts = self._store.find(self.ATTEMPTS)
        grouped: dict[str, list[dict[str, Any]]] = {}
        for attempt in attempts:
            grouped.setdefault(attempt.get("puzzle_id", ""), []).append(attempt)
        puzzles = {p["_id"]: p for p in self._store.find("puzzles")}
        for puzzle_id, items in grouped.items():
            if len(items) < min_attempts or puzzle_id not in puzzles:
                continue
            puzzle = puzzles[puzzle_id]
            observed = sum(1 for a in items if a.get("correct")) / len(items)
            expected = sum(float(a.get("expected_success") or 0) for a in items) / len(items)
            rows.append(
                CalibrationRow(
                    puzzle_id=puzzle_id,
                    title=puzzle.get("title", ""),
                    attempts=len(items),
                    expected_solve_rate=round(expected, 3),
                    observed_solve_rate=round(observed, 3),
                    delta=round(observed - expected, 3),
                    rating=float(puzzle.get("rating", 0)),
                )
            )
        rows.sort(key=lambda r: abs(r.delta), reverse=True)
        mean_abs = sum(abs(r.delta) for r in rows) / len(rows) if rows else 0.0
        return CalibrationResponse(rows=rows[:limit], mean_abs_delta=round(mean_abs, 3))


def _after(value: Any, since) -> bool:
    if value is None:
        return False
    if value.tzinfo is None:
        value = value.replace(tzinfo=since.tzinfo)
    return value >= since
