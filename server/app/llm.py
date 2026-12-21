"""LLM gateway.

The gateway is deliberately thin and defensive:

* one place that knows how to talk to OpenAI (timeouts, retries, JSON mode),
* every call is recorded in ``llm_calls`` for cost and latency analytics,
* failures never break gameplay - callers fall back to the deterministic
  offline forge and the failure is visible in analytics.

Swapping providers only requires a new ``_call_remote`` implementation.
"""

from __future__ import annotations

import json
import logging
import re
import time
from dataclasses import dataclass
from typing import Any

from .config import Settings
from .storage import Store
from .utils import new_id, utcnow

log = logging.getLogger("puzzleforge.llm")

_JSON_FENCE = re.compile(r"^\s*```(?:json)?\s*|\s*```\s*$", re.IGNORECASE)


@dataclass
class LLMResult:
    data: dict[str, Any]
    model: str
    provider: str
    prompt_tokens: int
    completion_tokens: int
    cost_usd: float
    latency_ms: int
    raw_text: str = ""


class LLMGateway:
    COLLECTION = "llm_calls"

    def __init__(self, settings: Settings, store: Store) -> None:
        self._settings = settings
        self._store = store
        self._provider = settings.resolved_provider
        self._model = settings.resolved_model
        self._client = None
        if settings.llm_enabled:
            try:
                from openai import OpenAI

                # DeepSeek exposes an OpenAI-compatible API, so the same SDK
                # works for both providers; only base_url / model differ.
                self._client = OpenAI(
                    api_key=settings.resolved_api_key,
                    base_url=settings.resolved_base_url,
                    timeout=settings.openai_timeout_seconds,
                    max_retries=0,  # retries handled here for observability
                )
            except Exception as exc:  # pragma: no cover - import/env issues
                log.warning("%s client unavailable, falling back to offline forge: %s", self._provider, exc)
                self._client = None

    @property
    def available(self) -> bool:
        return self._client is not None

    @property
    def mode(self) -> str:
        return self._model if self.available else "offline-forge"

    def complete_json(
        self,
        *,
        system: str,
        user: str,
        purpose: str,
        temperature: float = 0.85,
        max_tokens: int = 1400,
        model: str | None = None,
        reasoning_effort: str | None = None,
        timeout_seconds: float | None = None,
    ) -> LLMResult | None:
        """Return parsed JSON or ``None``; never raises for upstream failures.

        ``model`` / ``reasoning_effort`` / ``timeout_seconds`` let isolated
        experiments (M6 sandbox) use a cheaper model without changing the
        main-line configuration.
        """
        if not self.available:
            return None
        selected_model = model or self._model
        last_error = "unknown"
        for attempt in range(1, self._settings.llm_max_retries + 2):
            started = time.perf_counter()
            try:
                create_kwargs = {
                    "model": selected_model,
                    "messages": [
                        {"role": "system", "content": system},
                        {"role": "user", "content": user},
                    ],
                    "temperature": temperature,
                    "max_tokens": max_tokens,
                    "response_format": {"type": "json_object"},
                }
                effort = (
                    reasoning_effort
                    if reasoning_effort is not None
                    else self._settings.llm_reasoning_effort
                )
                if self._provider == "deepseek" and effort:
                    create_kwargs["reasoning_effort"] = effort
                if timeout_seconds is not None:
                    create_kwargs["timeout"] = timeout_seconds
                response = self._client.chat.completions.create(**create_kwargs)
                latency_ms = int((time.perf_counter() - started) * 1000)
                raw = (response.choices[0].message.content or "").strip()
                data = _parse_json(raw)
                usage = getattr(response, "usage", None)
                prompt_tokens = int(getattr(usage, "prompt_tokens", 0) or 0)
                completion_tokens = int(getattr(usage, "completion_tokens", 0) or 0)
                cost = (
                    prompt_tokens / 1_000_000 * self._settings.llm_input_usd_per_mtok
                    + completion_tokens / 1_000_000 * self._settings.llm_output_usd_per_mtok
                )
                result = LLMResult(
                    data=data,
                    model=selected_model,
                    provider=self._provider,
                    prompt_tokens=prompt_tokens,
                    completion_tokens=completion_tokens,
                    cost_usd=round(cost, 6),
                    latency_ms=latency_ms,
                    raw_text=raw,
                )
                self._record(purpose, result, ok=True, error=None)
                return result
            except Exception as exc:  # network, quota, schema, parse
                last_error = f"{type(exc).__name__}: {exc}"
                log.warning("LLM attempt %s/%s failed (%s): %s", attempt, self._settings.llm_max_retries + 1, purpose, last_error)
                time.sleep(min(1.5 * attempt, 4.0))
        self._record(
            purpose,
            LLMResult({}, self._model, self._provider, 0, 0, 0.0, 0),
            ok=False,
            error=last_error[:500],
        )
        return None

    def _record(self, purpose: str, result: LLMResult, *, ok: bool, error: str | None) -> None:
        try:
            self._store.insert(
                self.COLLECTION,
                {
                    "_id": new_id("llm"),
                    "purpose": purpose,
                    "provider": result.provider,
                    "model": result.model,
                    "prompt_tokens": result.prompt_tokens,
                    "completion_tokens": result.completion_tokens,
                    "cost_usd": result.cost_usd,
                    "latency_ms": result.latency_ms,
                    "ok": ok,
                    "error": error,
                    "created_at": utcnow(),
                },
            )
        except Exception:  # pragma: no cover - telemetry must never break a request
            log.exception("failed to record llm call")

    def usage_summary(self) -> dict[str, Any]:
        calls = self._store.find(self.COLLECTION)
        ok_calls = [c for c in calls if c.get("ok")]
        return {
            "calls": len(calls),
            "failed": len(calls) - len(ok_calls),
            "cost_usd": round(sum(float(c.get("cost_usd") or 0) for c in calls), 4),
            "p95_latency_ms": _p95([int(c.get("latency_ms") or 0) for c in ok_calls]),
            "tokens": sum(int(c.get("prompt_tokens") or 0) + int(c.get("completion_tokens") or 0) for c in calls),
        }


def _parse_json(raw: str) -> dict[str, Any]:
    cleaned = _JSON_FENCE.sub("", raw)
    try:
        value = json.loads(cleaned)
    except json.JSONDecodeError:
        start, end = cleaned.find("{"), cleaned.rfind("}")
        if start == -1 or end <= start:
            raise ValueError("model response contained no JSON object")
        value = json.loads(cleaned[start : end + 1])
    if not isinstance(value, dict):
        raise ValueError("model response JSON must be an object")
    return value


def _p95(values: list[int]) -> int:
    if not values:
        return 0
    ordered = sorted(values)
    idx = min(len(ordered) - 1, int(round(0.95 * (len(ordered) - 1))))
    return int(ordered[idx])
