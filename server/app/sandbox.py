"""M6 realtime generation sandbox.

Isolated from the main run loop: only reads/writes ``sandbox_scripts`` (or the
configured sandbox collection), calls the LLM with the cheap sandbox model,
enforces a daily call/cost budget, caches by prompt+seed and validates every
free-generated SceneScript with the M4 validator.
"""

from __future__ import annotations

import copy
import hashlib
import json
import threading
from typing import Any

from .config import Settings
from .errors import (
    BudgetExceeded,
    GenerationInvalid,
    RateLimited,
    SandboxDisabled,
    UpstreamUnavailable,
)
from .llm import LLMGateway
from .nightgen import sandbox_prompts, validate
from .schemas import (
    SandboxGenerateRequest,
    SandboxGenerateResponse,
    SandboxMeta,
    SandboxValidation,
)
from .security import RateLimiter
from .storage import Store
from .utils import new_id, utcnow


class SandboxService:
    def __init__(self, settings: Settings, store: Store, llm: LLMGateway) -> None:
        self._settings = settings
        self._store = store
        self._llm = llm
        self._limiter = RateLimiter(settings.sandbox_rate_limit_per_minute)
        self._lock = threading.RLock()

    @property
    def collection(self) -> str:
        return self._settings.sandbox_collection or "sandbox_scripts"

    # ------------------------------------------------------------------ guard
    def _ensure_enabled(self) -> None:
        if not self._settings.sandbox_enabled:
            raise SandboxDisabled(
                "M6 sandbox is disabled (set PUZZLEFORGE_SANDBOX_ENABLED=true to enable it)"
            )

    def _today_usage(self) -> tuple[int, float]:
        start = utcnow().replace(hour=0, minute=0, second=0, microsecond=0)
        calls = 0
        cost = 0.0
        for record in self._store.find("llm_calls", {"purpose": "sandbox.generate"}):
            created = record.get("created_at")
            if created is None:
                continue
            if getattr(created, "tzinfo", None) is None:
                created = created.replace(tzinfo=start.tzinfo)
            if created >= start:
                calls += 1
                cost += float(record.get("cost_usd") or 0.0)
        return calls, cost

    def _can_call(self) -> bool:
        calls, cost = self._today_usage()
        return (
            calls < self._settings.sandbox_max_calls_per_day
            and cost < self._settings.sandbox_daily_budget_usd
        )

    def _guard_budget(self) -> None:
        calls, cost = self._today_usage()
        if calls >= self._settings.sandbox_max_calls_per_day:
            raise BudgetExceeded(
                "sandbox daily call limit reached",
                details={
                    "calls": calls,
                    "max_calls_per_day": self._settings.sandbox_max_calls_per_day,
                },
            )
        if cost >= self._settings.sandbox_daily_budget_usd:
            raise BudgetExceeded(
                "sandbox daily cost budget reached",
                details={
                    "cost_usd": round(cost, 6),
                    "daily_budget_usd": self._settings.sandbox_daily_budget_usd,
                },
            )

    def _guard_rate(self, key_id: str) -> None:
        try:
            self._limiter.check(key_id)
        except RateLimited as exc:
            raise BudgetExceeded(
                "sandbox rate limit exceeded",
                details={"rate_limit_per_minute": self._settings.sandbox_rate_limit_per_minute},
            ) from exc

    # ------------------------------------------------------------------ cache
    def _cache_key(self, payload: SandboxGenerateRequest, model: str) -> str | None:
        if payload.seed is None:
            return None
        data = {
            "theme": payload.theme,
            "tier": payload.tier,
            "prompt_variant": payload.prompt_variant,
            "seed": payload.seed,
            "notes": payload.notes,
            "model": model,
            "prompt_version": sandbox_prompts.SANDBOX_PROMPT_VERSION,
        }
        canonical = json.dumps(data, ensure_ascii=False, sort_keys=True, separators=(",", ":"))
        return hashlib.sha256(canonical.encode("utf-8")).hexdigest()

    def _cached(self, key: str | None) -> SandboxGenerateResponse | None:
        if not key:
            return None
        found = self._store.find(
            self.collection, {"cache_key": key, "status": "active"}, limit=1
        )
        if not found:
            return None
        doc = found[0]
        meta = dict(doc.get("meta") or {})
        meta["cached"] = True
        return SandboxGenerateResponse(
            sandbox_id=doc["_id"],
            script=doc["script"],
            meta=SandboxMeta.model_validate(meta),
        )

    # ------------------------------------------------------------------ helpers
    def _validation(self, script: dict[str, Any]) -> tuple[validate.ValidationReport, SandboxValidation]:
        report = validate.validate_scene_script(script)
        errors = list(report.errors)
        solver_ok = not any(error.startswith("bfs.") for error in errors)
        spoiler_ok = not any(error.startswith("leak.") for error in errors)
        coverage_ok = not any(
            error.startswith("bfs.") or error.startswith("leak.") for error in errors
        )
        return report, SandboxValidation(
            schema_ok=coverage_ok,
            solver_ok=solver_ok,
            spoiler_ok=spoiler_ok,
            errors=errors,
        )

    def _normalize_script(
        self,
        raw: Any,
        payload: SandboxGenerateRequest,
        sandbox_id: str,
        model: str,
    ) -> dict[str, Any]:
        script = copy.deepcopy(raw) if isinstance(raw, dict) else {}
        script["schema_version"] = 1
        script["script_id"] = str(script.get("script_id") or f"sbx_{sandbox_id}")
        script["template_id"] = str(script.get("template_id") or "sandbox_free")
        script["title"] = str(script.get("title") or payload.theme or "沙盒关卡")
        script["cycle"] = 1
        script["day"] = 1
        script["tier"] = int(payload.tier)
        script["theme"] = str(script.get("theme") or "mist-harbor")
        try:
            script["estimated_seconds"] = int(script.get("estimated_seconds") or 240)
        except (TypeError, ValueError):
            script["estimated_seconds"] = 240

        for key in ("rooms", "items", "mechanisms", "goals"):
            if not isinstance(script.get(key), list):
                script[key] = []
        narrative = script.get("narrative") if isinstance(script.get("narrative"), dict) else {}
        if not isinstance(narrative.get("hints"), list):
            narrative["hints"] = []
        script["narrative"] = narrative

        rooms = script["rooms"]
        hotspot_count = 0
        distractor_count = 0
        for room in rooms:
            if not isinstance(room, dict):
                continue
            hotspots = room.get("hotspots") if isinstance(room.get("hotspots"), list) else []
            hotspot_count += len(hotspots)
            for hotspot in hotspots:
                if isinstance(hotspot, dict) and str(hotspot.get("id") or "").startswith("distractor_"):
                    distractor_count += 1

        meta = script.get("meta") if isinstance(script.get("meta"), dict) else {}
        meta["source"] = "sandbox"
        meta["model"] = model
        meta["room_count"] = len(rooms)
        meta["hotspot_count"] = hotspot_count
        meta["distractor_count"] = distractor_count
        step_count = meta.get("step_count")
        if not isinstance(step_count, int) or step_count <= 0:
            solved, shortest, _states = validate.solve_bfs(script)
            meta["step_count"] = shortest if solved and shortest > 0 else 1
        script["meta"] = meta
        return script

    def _store_attempt(
        self,
        *,
        sandbox_id: str,
        payload: SandboxGenerateRequest,
        script: dict[str, Any],
        meta: SandboxMeta,
        status: str,
        cache_key: str | None,
    ) -> None:
        doc = {
            "_id": sandbox_id,
            "sandbox_id": sandbox_id,
            "theme": payload.theme,
            "tier": payload.tier,
            "prompt_variant": payload.prompt_variant,
            "seed": payload.seed,
            "notes": payload.notes,
            "script": script,
            "meta": meta.model_dump(),
            "validation": meta.validation.model_dump(),
            "status": status,
            "cache_key": cache_key,
            "created_at": utcnow(),
        }
        self._store.insert(self.collection, doc)

    # ------------------------------------------------------------------ generate
    def generate(
        self, payload: SandboxGenerateRequest, *, key_id: str = "sandbox"
    ) -> SandboxGenerateResponse:
        self._ensure_enabled()
        self._guard_rate(key_id)
        model = self._settings.sandbox_model
        cache_key = self._cache_key(payload, model)
        with self._lock:
            cached = self._cached(cache_key)
            if cached is not None:
                return cached

            if not self._llm.available:
                raise UpstreamUnavailable(
                    "sandbox requires a configured LLM (DeepSeek/OpenAI API key); "
                    "the gateway is currently in offline-forge mode"
                )

            system, user = sandbox_prompts.build_sandbox_messages(payload)
            last_validation: SandboxValidation | None = None
            last_errors: list[str] = []
            last_sandbox_id = ""
            last_meta: SandboxMeta | None = None
            self._guard_budget()
            for attempt in range(2):
                if attempt > 0 and not self._can_call():
                    break
                sandbox_id = new_id("sbx")
                last_sandbox_id = sandbox_id
                result = self._llm.complete_json(
                    system=system,
                    user=user,
                    purpose="sandbox.generate",
                    temperature=0.85,
                    max_tokens=self._settings.sandbox_max_tokens,
                    model=model,
                    reasoning_effort=self._settings.sandbox_reasoning_effort,
                    timeout_seconds=self._settings.sandbox_timeout_seconds,
                )
                if result is None:
                    last_errors = ["upstream LLM call failed"]
                    continue
                script = self._normalize_script(result.data, payload, sandbox_id, result.model)
                report, validation = self._validation(script)
                meta = SandboxMeta(
                    model=result.model,
                    prompt_variant=payload.prompt_variant,
                    latency_ms=int(result.latency_ms),
                    prompt_tokens=int(result.prompt_tokens),
                    completion_tokens=int(result.completion_tokens),
                    cost_usd=float(result.cost_usd),
                    validation=validation,
                    cached=False,
                )
                if report.ok:
                    self._store_attempt(
                        sandbox_id=sandbox_id,
                        payload=payload,
                        script=script,
                        meta=meta,
                        status="active",
                        cache_key=cache_key,
                    )
                    return SandboxGenerateResponse(sandbox_id=sandbox_id, script=script, meta=meta)
                last_validation = validation
                last_errors = list(validation.errors)
                last_meta = meta
                self._store_attempt(
                    sandbox_id=sandbox_id,
                    payload=payload,
                    script=script,
                    meta=meta,
                    status="invalid",
                    cache_key=None,
                )

            if last_validation is not None:
                details: dict[str, Any] = {
                    "sandbox_id": last_sandbox_id,
                    "errors": last_errors,
                    "validation": last_validation.model_dump(),
                }
                if last_meta is not None:
                    details.update(
                        {
                            "model": last_meta.model,
                            "prompt_variant": last_meta.prompt_variant,
                            "latency_ms": last_meta.latency_ms,
                            "prompt_tokens": last_meta.prompt_tokens,
                            "completion_tokens": last_meta.completion_tokens,
                            "cost_usd": last_meta.cost_usd,
                        }
                    )
                raise GenerationInvalid(
                    "sandbox generated an invalid SceneScript",
                    details=details,
                )
            raise UpstreamUnavailable(
                "sandbox generation failed",
                details={"attempts": 2, "errors": last_errors},
            )
