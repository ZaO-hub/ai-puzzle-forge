"""Small shared helpers."""

from __future__ import annotations

import math
import re
import secrets
import unicodedata
from datetime import datetime, timezone
from typing import Any


def utcnow() -> datetime:
    return datetime.now(timezone.utc)


def new_id(prefix: str = "") -> str:
    token = secrets.token_hex(9)
    return f"{prefix}_{token}" if prefix else token


def clamp(value: float, low: float, high: float) -> float:
    return max(low, min(high, value))


def normalize_answer(text: str) -> str:
    """Normalise a player answer before server-side verification.

    Handles full-width characters, whitespace, case and common Chinese
    punctuation so that cosmetic differences do not fail a correct answer.
    """
    if text is None:
        return ""
    normalised = unicodedata.normalize("NFKC", str(text)).strip().lower()
    normalised = re.sub(r"\s+", "", normalised)
    normalised = normalised.replace("，", ",").replace("。", ".")
    normalised = re.sub(r"[,\-_.·、/|→>＞]", "", normalised)
    return normalised


def percentile(values: list[float], pct: float) -> float:
    if not values:
        return 0.0
    ordered = sorted(values)
    if len(ordered) == 1:
        return float(ordered[0])
    rank = (len(ordered) - 1) * clamp(pct, 0.0, 1.0)
    low = math.floor(rank)
    high = math.ceil(rank)
    if low == high:
        return float(ordered[low])
    weight = rank - low
    return float(ordered[low] * (1 - weight) + ordered[high] * weight)


def truncate(text: str, limit: int = 280) -> str:
    text = (text or "").strip()
    return text if len(text) <= limit else text[: limit - 1] + "…"


def to_jsonable(value: Any) -> Any:
    if isinstance(value, datetime):
        return value.astimezone(timezone.utc).isoformat().replace("+00:00", "Z")
    if isinstance(value, dict):
        return {k: to_jsonable(v) for k, v in value.items()}
    if isinstance(value, (list, tuple)):
        return [to_jsonable(v) for v in value]
    return value
