"""Narrative fragments: defaults, conflict/taboo checks and fact schedule validation."""

from __future__ import annotations

import re
from typing import Any

from .validate import ValidationReport

TABOO_PHRASES = (
    "老秦还活着",
    "老秦没死",
    "亲属",
    "怪物",
    "鬼",
    "第二个守夜人组织",
)
TRUE_ENDING_KEYWORDS = ("船头", "把灯递给你", "长明")


def _length(text: str) -> int:
    # Count visible characters (Chinese punctuation included, whitespace ignored).
    return len(re.sub(r"\s+", "", text or ""))


def default_fragment_text(slot: dict[str, Any], variant: int = 0) -> str:
    choices = slot.get("text_choices")
    if isinstance(choices, list) and choices:
        return str(choices[variant % len(choices)])
    return str(slot.get("default") or slot.get("text") or "")


def validate_fragment(
    slot: dict[str, Any],
    text: str,
    facts: dict[str, dict[str, Any]],
) -> ValidationReport:
    report = ValidationReport()
    text = str(text or "").strip()
    min_len = int(slot.get("min_len", 30))
    max_len = int(slot.get("max_len", 120))
    length = _length(text)
    if length < min_len:
        report.error("fragment.length", f"{slot.get('slot')}: text is too short ({length} < {min_len})")
    if length > max_len:
        report.error("fragment.length", f"{slot.get('slot')}: text is too long ({length} > {max_len})")
    refs = list(slot.get("facts_refs") or [])
    if not refs:
        report.error("fragment.facts_refs", f"{slot.get('slot')}: must reference at least one fact")
    day = int(slot.get("day", 1))
    for ref in refs:
        fact = facts.get(ref)
        if not fact:
            report.error("fragment.fact_unknown", f"{slot.get('slot')}: unknown fact {ref}")
        elif int(fact.get("unlock_day", 1)) > day:
            report.error(
                "fragment.fact_locked",
                f"{slot.get('slot')}: fact {ref} unlocks on day {fact.get('unlock_day')} but slot is day {day}",
            )
    for phrase in TABOO_PHRASES:
        if phrase in text:
            report.error("fragment.taboo", f"{slot.get('slot')}: contains taboo phrase {phrase!r}")
    if day < 16:
        for keyword in TRUE_ENDING_KEYWORDS:
            if keyword in text:
                report.error(
                    "fragment.true_ending_leak",
                    f"{slot.get('slot')}: contains true-ending keyword {keyword!r} before day 16",
                )
    for fact_id, fact in facts.items():
        if int(fact.get("unlock_day", 1)) <= day:
            continue
        for keyword in fact.get("keywords") or []:
            if str(keyword) and str(keyword) in text:
                report.error(
                    "fragment.fact_leak",
                    f"{slot.get('slot')}: mentions locked fact {fact_id} keyword {keyword!r}",
                )
    return report
