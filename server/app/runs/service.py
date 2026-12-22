"""Run loop service: create/resume, daily payload, settlement, endings, scripts."""

from __future__ import annotations

import json
import logging
import threading
from pathlib import Path
from typing import Any

from ..config import REPO_ROOT, Settings
from ..errors import Conflict, NotFound, UpstreamUnavailable, ValidationFailed
from ..schemas import (
    CycleResultResponse,
    DayCompleteRequest,
    DayCompleteResponse,
    DayComponentsResponse,
    DayMetricsIn,
    DayPayloadResponse,
    DayResultResponse,
    EndingResponse,
    NightScriptImportError,
    NightScriptImportResponse,
    NightScriptListResponse,
    NightScriptPublic,
    NextDayResponse,
    RunAnalyticsResponse,
    RunDayPoint,
    RunStateResponse,
)
from ..storage import Store
from ..utils import new_id, utcnow
from . import scoring

log = logging.getLogger("puzzleforge.runs")

COLLECTION_RUNS = "runs"
COLLECTION_DAYS = "run_days"
COLLECTION_SCRIPTS = "night_scripts"
COLLECTION_ENDINGS = "endings"

DEFAULT_ENDINGS: dict[str, dict[str, str]] = {
    "end_1": {
        "title": "灯灭",
        "text": "雾吞没了最后一格灯油。灯塔暗下去，海面上只剩下潮声。",
        "trigger_rule": "cycles_passed = 0",
    },
    "end_2": {
        "title": "回声",
        "text": "你守住了一个周期。灯的余温还在，雾里却传来不属于你的回声。",
        "trigger_rule": "cycles_passed = 1",
    },
    "end_3": {
        "title": "雾潮",
        "text": "两个周期的光撑住了堤岸。潮水仍在上涨，灯塔的墙开始渗出水痕。",
        "trigger_rule": "cycles_passed = 2",
    },
    "end_4": {
        "title": "长明",
        "text": "三个周期过去，灯火没有熄灭。雾港的轮廓重新浮出海面，灯塔长明。",
        "trigger_rule": "cycles_passed = 3",
    },
}


def _day_id(run_id: str, day: int) -> str:
    return f"{run_id}_{day}"


def _survey_value(survey: str | None) -> str | None:
    return survey if survey in scoring.SURVEY_DELTA else None


class RunService:
    def __init__(self, settings: Settings, store: Store) -> None:
        self._settings = settings
        self._store = store
        self._lock = threading.RLock()
        self._nightgen = None

    def set_nightgen(self, nightgen: Any) -> None:
        """Attach the generation service after container construction."""
        self._nightgen = nightgen

    # --------------------------------------------------------------- lifecycle
    def ensure_default_endings(self) -> None:
        """Populate the endings collection from content/endings.json (fallback copy)."""
        endings = dict(DEFAULT_ENDINGS)
        try:
            path = Path(REPO_ROOT) / "content" / "endings.json"
            if path.is_file():
                payload = json.loads(path.read_text(encoding="utf-8"))
                items = payload.get("endings", payload) if isinstance(payload, dict) else payload
                for item in items or []:
                    if isinstance(item, dict) and item.get("ending_id"):
                        endings[str(item["ending_id"])] = {
                            "title": item.get("title") or "",
                            "text": item.get("text") or "",
                            "trigger_rule": item.get("trigger_rule") or "",
                        }
        except (OSError, json.JSONDecodeError, TypeError):
            log.warning("content/endings.json could not be loaded; using built-in endings")
        for ending_id, data in endings.items():
            if self._store.get(COLLECTION_ENDINGS, ending_id) is None:
                self._store.insert(
                    COLLECTION_ENDINGS,
                    {
                        "_id": ending_id,
                        "title": data["title"],
                        "text": data["text"],
                        "trigger_rule": data["trigger_rule"],
                        "created_at": utcnow(),
                    },
                )

    # -------------------------------------------------------------------- runs
    def create_run(self, player_id: str) -> RunStateResponse:
        with self._lock:
            active = self._store.find(
                COLLECTION_RUNS,
                {"player_id": player_id, "status": "active"},
                sort=("updated_at", -1),
                limit=1,
            )
            if active:
                return self.to_run_state(active[0])
            now = utcnow()
            doc = {
                "_id": new_id("run"),
                "player_id": player_id,
                "status": "active",
                "ending_id": None,
                "day": 1,
                "cycle": 1,
                "lives": scoring.LIVES_START,
                "skill_rating": scoring.SKILL_START,
                "tier": 1,
                "tier_curve": [1],
                "cycle_scores": [],
                "cycles_passed": 0,
                "used_script_ids": [],
                "fog_base_tier": None,
                "pending_day": None,
                "pending_script_id": None,
                "created_at": now,
                "updated_at": now,
                "ended_at": None,
            }
            stored = self._store.insert(COLLECTION_RUNS, doc)
            log.info("run %s started for %s", stored["_id"], player_id)
            return self.to_run_state(stored)

    def get_run_doc(self, run_id: str) -> dict[str, Any]:
        run = self._store.get(COLLECTION_RUNS, run_id)
        if not run:
            raise NotFound(f"run {run_id} not found")
        return run

    def get_run(self, run_id: str) -> RunStateResponse:
        return self.to_run_state(self.get_run_doc(run_id))

    def to_run_state(self, run: dict[str, Any]) -> RunStateResponse:
        cycle_scores = []
        for item in run.get("cycle_scores") or []:
            if isinstance(item, dict):
                cycle_scores.append(scoring.round1(float(item.get("average", 0.0))))
            else:
                cycle_scores.append(scoring.round1(float(item)))
        return RunStateResponse(
            run_id=run["_id"],
            player_id=run.get("player_id", ""),
            status=run.get("status", "active"),
            ending_id=run.get("ending_id") or None,
            day=int(run.get("day", 1)),
            cycle=int(run.get("cycle", 1)),
            lives=int(run.get("lives", scoring.LIVES_START)),
            tier=int(run.get("tier", 1)),
            skill_rating=float(run.get("skill_rating", scoring.SKILL_START)),
            cycle_scores=cycle_scores,
            tier_curve=[int(v) for v in (run.get("tier_curve") or [1])],
            created_at=run.get("created_at"),
            updated_at=run.get("updated_at"),
        )

    # ------------------------------------------------------------------ day payload
    def get_day(self, run_id: str, day: int) -> DayPayloadResponse:
        with self._lock:
            run = self.get_run_doc(run_id)
            if run.get("status") != "active":
                raise Conflict("run has ended", details={"status": run.get("status")})
            if int(day) != int(run.get("day", 1)):
                raise Conflict(
                    f"requested day {day} but run is on day {run.get('day')}",
                    details={"day": day, "current_day": run.get("day")},
                )

            script_doc = self._script_for_day(run)
            if script_doc is None:
                raise UpstreamUnavailable(
                    "no active night script is available",
                    details={"tier": run.get("tier"), "cycle": run.get("cycle")},
                )

            patch: dict[str, Any] = {}
            if run.get("pending_day") != day or run.get("pending_script_id") != script_doc["_id"]:
                used = [s for s in (run.get("used_script_ids") or []) if s != script_doc["_id"]]
                used.append(script_doc["_id"])
                patch.update(
                    {
                        "pending_day": day,
                        "pending_script_id": script_doc["_id"],
                        "used_script_ids": used,
                    }
                )
            curve = list(run.get("tier_curve") or [1])
            while len(curve) < day:
                curve.append(int(run.get("tier", 1)))
            if curve != run.get("tier_curve"):
                patch["tier_curve"] = curve
            if patch:
                patch["updated_at"] = utcnow()
                self._store.update(COLLECTION_RUNS, run_id, patch)

            already_completed = self._store.get(COLLECTION_DAYS, _day_id(run_id, day)) is not None
            return DayPayloadResponse(
                run_id=run_id,
                day=int(day),
                cycle=int(run.get("cycle", 1)),
                tier=int(run.get("tier", 1)),
                script=script_doc["script"],
                already_completed=already_completed,
            )

    # ------------------------------------------------------------------ settlement
    def complete_day(self, run_id: str, day: int, request: DayCompleteRequest) -> DayCompleteResponse:
        with self._lock:
            run = self.get_run_doc(run_id)
            existing = self._store.get(COLLECTION_DAYS, _day_id(run_id, day))
            if existing:
                return DayCompleteResponse.model_validate(existing["response"])

            if run.get("status") != "active":
                raise Conflict("run has ended", details={"status": run.get("status")})
            if int(day) != int(run.get("day", 1)):
                raise Conflict(
                    f"requested day {day} but run is on day {run.get('day')}",
                    details={"day": day, "current_day": run.get("day")},
                )

            metrics = request.metrics
            self._validate_metrics(metrics)
            survey = _survey_value(request.survey)

            script_doc = self._script_for_day(run)
            if script_doc is None:
                raise UpstreamUnavailable(
                    "no active night script is available",
                    details={"tier": run.get("tier"), "cycle": run.get("cycle")},
                )
            script = script_doc.get("script") or {}
            expected = scoring.expected_seconds_of(script)

            current_tier = int(run.get("tier", 1))
            if metrics.abandoned:
                components = {
                    "completion": 0.0,
                    "speed": 0.0,
                    "hint": 0.0,
                    "mistake": 0.0,
                    "investigation": 0.0,
                }
                score = 0.0
            else:
                score, components = scoring.compute_day_score(metrics, expected)

            lives_before = int(run.get("lives", scoring.LIVES_START))
            lost_life = bool(metrics.abandoned) or score < 50.0
            lives_after = max(0, lives_before - (1 if lost_life else 0))

            new_skill = scoring.update_skill_rating(
                float(run.get("skill_rating", scoring.SKILL_START)), score, current_tier
            )

            if day < 15:
                next_tier = scoring.compute_next_tier(new_skill, current_tier, day + 1, survey)
            elif day == 15:
                next_tier = min(6, current_tier)
            else:
                base_tier = int(run.get("fog_base_tier") or current_tier)
                next_tier = scoring.fog_next_tier(base_tier, day + 1)

            curve_before = list(run.get("tier_curve") or [1])
            while len(curve_before) < day:
                curve_before.append(current_tier)

            cycle_result: CycleResultResponse | None = None
            cycles_passed = int(run.get("cycles_passed", 0))
            if day in (5, 10, 15):
                prior = self._store.find(COLLECTION_DAYS, {"run_id": run_id})
                scores_by_day = {int(item["day"]): float(item.get("score", 0.0)) for item in prior}
                scores_by_day[int(day)] = score
                cycle_scores = [scores_by_day.get(d, 0.0) for d in range(day - 4, day + 1)]
                average = scoring.cycle_average(cycle_scores)
                passed = average >= scoring.CYCLE_THRESHOLD
                tier_curve = [int(v) for v in curve_before[day - 5 : day]]
                cycle_result = CycleResultResponse(
                    cycle=day // 5,
                    scores=[round(float(s), 1) for s in cycle_scores],
                    average=average,
                    threshold=scoring.CYCLE_THRESHOLD,
                    passed=passed,
                    tier_curve=tier_curve,
                    summary_text=(
                        "灯火稳住了这个周期，雾暂时退了一步。"
                        if passed
                        else "五夜的努力没能撑住灯油，周期未通过。"
                    ),
                )
                if passed:
                    cycles_passed += 1

            ending: EndingResponse | None = None
            next_day: NextDayResponse | None = None
            if lives_after == 0 or (cycle_result is not None and not cycle_result.passed):
                ending_id = scoring.ending_id_for(cycles_passed)
                ending = self._ending_response(ending_id, cycles_passed, day)
            else:
                next_day = NextDayResponse(day=day + 1, cycle=scoring.cycle_of_day(day + 1))

            response = DayCompleteResponse(
                day_result=DayResultResponse(
                    day=day,
                    score=score,
                    components=DayComponentsResponse(**components),
                    lives_before=lives_before,
                    lives_after=lives_after,
                    lives_delta=lives_after - lives_before,
                    tier=current_tier,
                    next_tier=next_tier,
                    survey=survey,
                ),
                cycle=cycle_result,
                ending=ending,
                next=next_day,
            )

            now = utcnow()
            day_doc = {
                "_id": _day_id(run_id, day),
                "run_id": run_id,
                "day": day,
                "cycle": int(run.get("cycle", 1)),
                "tier": current_tier,
                "script_id": script_doc["_id"],
                "metrics": metrics.model_dump(),
                "components": components,
                "score": score,
                "survey": survey,
                "lives_before": lives_before,
                "lives_after": lives_after,
                "lives_delta": lives_after - lives_before,
                "next_tier": next_tier,
                "cycle_result": cycle_result.model_dump() if cycle_result else None,
                "ending": ending.model_dump() if ending else None,
                "next": next_day.model_dump() if next_day else None,
                "completed_at": now,
                "response": response.model_dump(),
            }

            run_patch: dict[str, Any] = {
                "lives": lives_after,
                "skill_rating": new_skill,
                "tier": next_tier,
                "cycles_passed": cycles_passed,
                "tier_curve": curve_before + [next_tier],
                "updated_at": now,
            }
            if cycle_result is not None:
                cycle_scores_internal = list(run.get("cycle_scores") or [])
                cycle_scores_internal.append(cycle_result.model_dump())
                run_patch["cycle_scores"] = cycle_scores_internal
            if day == 15:
                run_patch["fog_base_tier"] = current_tier
            if ending is not None:
                run_patch["status"] = "ended"
                run_patch["ending_id"] = ending.ending_id
                run_patch["day"] = day
                run_patch["ended_at"] = now
                run_patch["pending_day"] = None
                run_patch["pending_script_id"] = None
            else:
                run_patch["day"] = day + 1
                run_patch["cycle"] = scoring.cycle_of_day(day + 1)
                run_patch["pending_day"] = None
                run_patch["pending_script_id"] = None

            try:
                self._store.insert(COLLECTION_DAYS, day_doc)
            except ValueError:
                # Another worker won the race on the unique day id: replay its result.
                stored = self._store.get(COLLECTION_DAYS, _day_id(run_id, day))
                if stored:
                    return DayCompleteResponse.model_validate(stored["response"])
                raise
            self._store.update(COLLECTION_RUNS, run_id, run_patch)
            return response

    def _validate_metrics(self, metrics: DayMetricsIn) -> None:
        if metrics.abandoned:
            return
        if metrics.puzzle_solved > metrics.puzzle_total:
            raise ValidationFailed(
                "metrics.puzzle_solved cannot exceed metrics.puzzle_total",
                details={"puzzle_total": metrics.puzzle_total, "puzzle_solved": metrics.puzzle_solved},
            )
        if metrics.investigations_done > metrics.investigations_total:
            raise ValidationFailed(
                "metrics.investigations_done cannot exceed metrics.investigations_total",
                details={
                    "investigations_total": metrics.investigations_total,
                    "investigations_done": metrics.investigations_done,
                },
            )

    def _ending_response(self, ending_id: str, cycles_passed: int, day: int) -> EndingResponse:
        doc = self._store.get(COLLECTION_ENDINGS, ending_id) or {}
        fallback = DEFAULT_ENDINGS.get(ending_id, {"title": ending_id, "text": ""})
        return EndingResponse(
            ending_id=ending_id,
            title=doc.get("title") or fallback.get("title", ""),
            text=doc.get("text") or fallback.get("text", ""),
            cycles_passed=cycles_passed,
            day=day,
        )

    # -------------------------------------------------------------- script selection
    @staticmethod
    def _recency_score(values: list[str], value: str) -> int:
        score = 0
        for index, item in enumerate(values):
            if item == value:
                score += index + 1
        return score

    @staticmethod
    def _mechanism_signature(doc: dict[str, Any]) -> str:
        script = doc.get("script") if isinstance(doc.get("script"), dict) else {}
        types = sorted(
            {
                str(mechanism.get("type"))
                for mechanism in (script.get("mechanisms") or [])
                if isinstance(mechanism, dict) and mechanism.get("type")
            }
        )
        return "|".join(types)

    def _diversity_context(
        self, run: dict[str, Any]
    ) -> tuple[list[str], list[str], list[str]]:
        used_ordered = [str(s) for s in (run.get("used_script_ids") or []) if s]
        recent_templates: list[str] = []
        recent_signatures: list[str] = []
        for script_id in used_ordered[-3:]:
            previous = self._store.get(COLLECTION_SCRIPTS, script_id)
            if not previous:
                continue
            recent_templates.append(str(previous.get("template_id") or ""))
            recent_signatures.append(self._mechanism_signature(previous))
        return used_ordered, recent_templates, recent_signatures

    def _used_puzzle_ids(self, used_script_ids: list[str]) -> list[str]:
        """Collect bank puzzle ids from every script already used in this run."""
        puzzle_ids: list[str] = []
        seen: set[str] = set()
        for script_id in used_script_ids:
            doc = self._store.get(COLLECTION_SCRIPTS, script_id)
            script = doc.get("script") if isinstance(doc, dict) and isinstance(doc.get("script"), dict) else {}
            for mechanism in script.get("mechanisms") or []:
                if not isinstance(mechanism, dict):
                    continue
                puzzle_id = str(mechanism.get("puzzle_id") or "")
                if puzzle_id and puzzle_id not in seen:
                    seen.add(puzzle_id)
                    puzzle_ids.append(puzzle_id)
        return puzzle_ids

    def _generate_script_for_run(self, run: dict[str, Any]) -> dict[str, Any] | None:
        if not bool(getattr(self._settings, "generate_daily_scripts", False)):
            return None
        if self._nightgen is None:
            return None
        used_ordered, recent_templates, recent_signatures = self._diversity_context(run)
        try:
            doc = self._nightgen.generate_for_run(
                run_id=str(run.get("_id") or ""),
                day=int(run.get("day", 1)),
                tier=int(run.get("tier", 1)),
                cycle=int(run.get("cycle", 1)),
                used_script_ids=used_ordered,
                recent_template_ids=recent_templates,
                recent_signatures=recent_signatures,
                used_puzzle_ids=self._used_puzzle_ids(used_ordered),
            )
        except Exception:  # generation is best-effort; fall back to stored scripts
            log.exception("on-demand night generation failed for run %s", run.get("_id"))
            return None
        if doc is not None:
            log.info(
                "generated night %s for run %s day %s (template=%s)",
                doc.get("_id"),
                run.get("_id"),
                run.get("day"),
                doc.get("template_id"),
            )
        return doc

    def _script_for_day(self, run: dict[str, Any]) -> dict[str, Any] | None:
        """Return the script selected for run.day, reusing the pending choice."""
        pending_day = run.get("pending_day")
        pending_script_id = run.get("pending_script_id")
        if pending_day == run.get("day") and pending_script_id:
            doc = self._store.get(COLLECTION_SCRIPTS, pending_script_id)
            if doc and doc.get("status") == "active":
                return doc
        generated = self._generate_script_for_run(run)
        if generated is not None:
            return generated
        return self._select_script(run)

    def _select_script(self, run: dict[str, Any]) -> dict[str, Any] | None:
        active = [
            doc
            for doc in self._store.find(COLLECTION_SCRIPTS, {"status": "active"})
            if isinstance(doc.get("script"), dict)
        ]
        if not active:
            return None
        active.sort(key=lambda d: (str(d.get("created_at") or ""), str(d["_id"])))
        used_ordered, recent_templates, recent_signatures = self._diversity_context(run)
        used = set(used_ordered)
        cycle = int(run.get("cycle", 1))
        tier = int(run.get("tier", 1))

        def diversity_rank(doc: dict[str, Any]) -> tuple[int, int, str, str]:
            template = str(doc.get("template_id") or "")
            signature = self._mechanism_signature(doc)
            return (
                self._recency_score(recent_templates, template),
                self._recency_score(recent_signatures, signature),
                str(doc.get("created_at") or ""),
                str(doc["_id"]),
            )

        def in_cycle(doc: dict[str, Any]) -> bool:
            return int(doc.get("cycle_min", 1)) <= cycle <= int(doc.get("cycle_max", 4))

        tiers_order = [tier]
        for delta in range(1, 6):
            for candidate in (tier - delta, tier + delta):
                if 1 <= candidate <= 6:
                    tiers_order.append(candidate)

        # Never repeat a script while any tier still has an unused one. The
        # closest tier wins, then same-cycle, then template/mechanism diversity.
        for candidate_tier in tiers_order:
            pool = [d for d in active if int(d.get("tier", 0)) == candidate_tier]
            unused_pool = [d for d in pool if d["_id"] not in used]
            if not unused_pool:
                continue
            cyc_unused = [d for d in unused_pool if in_cycle(d)]
            candidates = cyc_unused or unused_pool
            return sorted(candidates, key=diversity_rank)[0]

        # All scripts are exhausted: fall back to a used one, still preferring
        # the current tier, the current cycle, and variety.
        for candidate_tier in tiers_order:
            pool = [d for d in active if int(d.get("tier", 0)) == candidate_tier]
            if not pool:
                continue
            cyc = [d for d in pool if in_cycle(d)]
            candidates = cyc or pool
            return sorted(candidates, key=diversity_rank)[0]
        return sorted(active, key=diversity_rank)[0] if active else None

    # ---------------------------------------------------------- night script admin
    def import_night_scripts(self, items: list[dict[str, Any]]) -> NightScriptImportResponse:
        imported = updated = rejected = 0
        errors: list[NightScriptImportError] = []
        now = utcnow()
        with self._lock:
            for index, item in enumerate(items):
                script_id: str | None = None
                try:
                    doc = self._normalize_script_item(item, now)
                    script_id = doc["_id"]
                    existing = self._store.get(COLLECTION_SCRIPTS, script_id)
                    if existing:
                        patch = {k: v for k, v in doc.items() if k != "_id"}
                        patch["created_at"] = existing.get("created_at", now)
                        self._store.update(COLLECTION_SCRIPTS, script_id, patch)
                        updated += 1
                    else:
                        self._store.insert(COLLECTION_SCRIPTS, doc)
                        imported += 1
                except ValueError as exc:
                    rejected += 1
                    errors.append(
                        NightScriptImportError(index=index, script_id=script_id, message=str(exc))
                    )
        return NightScriptImportResponse(
            imported=imported, updated=updated, rejected=rejected, errors=errors
        )

    def _normalize_script_item(self, item: dict[str, Any], now) -> dict[str, Any]:
        if not isinstance(item, dict):
            raise ValueError("item must be an object")
        wrapper = item if isinstance(item.get("script"), dict) else {}
        script = wrapper["script"] if wrapper else item
        if not isinstance(script, dict):
            raise ValueError("script must be an object")
        if script.get("schema_version") != 1:
            raise ValueError("script.schema_version must be 1")
        script_id = wrapper.get("script_id") or script.get("script_id")
        if not isinstance(script_id, str) or not script_id.strip():
            raise ValueError("script_id is required")
        script_id = script_id.strip()

        raw_tier = wrapper.get("tier") if wrapper.get("tier") is not None else script.get("tier")
        try:
            tier = int(raw_tier)
        except (TypeError, ValueError):
            raise ValueError("tier must be an integer 1..6") from None
        if not 1 <= tier <= 6:
            raise ValueError("tier must be 1..6")

        cycle_min = wrapper.get("cycle_min", 1)
        cycle_max = wrapper.get("cycle_max", 4)
        try:
            cycle_min = int(cycle_min)
            cycle_max = int(cycle_max)
        except (TypeError, ValueError):
            raise ValueError("cycle_min/cycle_max must be integers") from None
        if not 1 <= cycle_min <= cycle_max <= 4:
            raise ValueError("cycle range must satisfy 1 <= cycle_min <= cycle_max <= 4")

        status = wrapper.get("status") or "active"
        if status not in {"active", "quarantined"}:
            raise ValueError("status must be active or quarantined")

        meta = script.get("meta") if isinstance(script.get("meta"), dict) else {}
        source = wrapper.get("source") or meta.get("source") or "manual"
        model = wrapper.get("model") if "model" in wrapper else meta.get("model")
        template_id = wrapper.get("template_id") or script.get("template_id") or ""

        doc = {
            "_id": script_id,
            "script_id": script_id,
            "template_id": template_id,
            "tier": tier,
            "cycle_min": cycle_min,
            "cycle_max": cycle_max,
            "script": script,
            "status": status,
            "source": source,
            "model": model,
            "created_at": now,
            "updated_at": now,
        }
        for key in ("fills_hash", "prompt_version", "validation"):
            if key in wrapper:
                doc[key] = wrapper[key]
        return doc

    def list_night_scripts(self, *, tier: int | None = None, status: str | None = None) -> NightScriptListResponse:
        filters: dict[str, Any] = {}
        if tier is not None:
            filters["tier"] = tier
        if status:
            filters["status"] = status
        docs = self._store.find(COLLECTION_SCRIPTS, filters or None)
        docs.sort(key=lambda d: (int(d.get("tier", 0)), str(d.get("_id", ""))))
        items = [
            NightScriptPublic(
                script_id=doc["_id"],
                template_id=str(doc.get("template_id") or ""),
                tier=int(doc.get("tier", 1)),
                cycle_min=int(doc.get("cycle_min", 1)),
                cycle_max=int(doc.get("cycle_max", 4)),
                status=str(doc.get("status") or "active"),
                source=str(doc.get("source") or "manual"),
                model=doc.get("model"),
                fills_hash=doc.get("fills_hash"),
                prompt_version=doc.get("prompt_version"),
                validation=doc.get("validation"),
                created_at=doc.get("created_at"),
                updated_at=doc.get("updated_at"),
                script=doc.get("script") or {},
            )
            for doc in docs
        ]
        return NightScriptListResponse(total=len(items), items=items)

    # ------------------------------------------------------------- analytics detail
    def run_report(self, run_id: str) -> RunAnalyticsResponse:
        run = self.get_run_doc(run_id)
        day_docs = self._store.find(COLLECTION_DAYS, {"run_id": run_id}, sort=("day", 1))
        cycle_scores = [
            CycleResultResponse.model_validate(item)
            for item in (run.get("cycle_scores") or [])
            if isinstance(item, dict)
        ]
        return RunAnalyticsResponse(
            run_id=run["_id"],
            player_id=run.get("player_id", ""),
            status=run.get("status", "active"),
            ending_id=run.get("ending_id") or None,
            days=[
                RunDayPoint(
                    day=int(doc["day"]),
                    score=float(doc.get("score", 0.0)),
                    tier=int(doc.get("tier", 1)),
                    lives=int(doc.get("lives_after", 0)),
                    survey=doc.get("survey"),
                )
                for doc in day_docs
            ],
            cycle_scores=cycle_scores,
        )
