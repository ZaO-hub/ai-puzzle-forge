"""Derive small, fair clue texts for mechanisms.

Templates fill the answer and the scene text, but the raw answer should not be
the only thing the player has.  These clues are rendered inside the mechanism
panel and introduce a real transformation:

* symbol_lock: a legend + an encoded number sequence (substitution)
* switch_sequence: a legend + an encoded symbol sequence (substitution)
* slider: a relative arithmetic instruction (count up/down from an endpoint)

mirror_light needs no text clue: the beam and the mirror layout are the puzzle.
"""

from __future__ import annotations

from typing import Any


def _digits_for_symbols(symbols: list[str]) -> dict[str, str]:
    # Reverse numbering makes the legend less likely to coincide with the
    # natural left-to-right reading of the lock.
    total = len(symbols)
    return {symbol: str(total - index) for index, symbol in enumerate(symbols)}


def _symbol_for_switches(switches: list[dict[str, Any]], count: int) -> dict[str, str]:
    pool = ["△", "□", "○", "◇", "✧", "☆"]
    mapping: dict[str, str] = {}
    for index, switch in enumerate(switches):
        label = str(switch.get("label") or switch.get("id") or "").strip()
        if not label:
            continue
        mapping[str(switch.get("id") or "")] = pool[index % len(pool)]
        mapping[label] = pool[index % len(pool)]
    return mapping


def _quoted_map(parts: list[tuple[str, str]]) -> str:
    return "，".join(f"{left}={right}" for left, right in parts)


def build_mechanism_clue(
    mechanism_type: str,
    params: dict[str, Any],
    answer: list[str],
) -> list[str]:
    """Return one or two short clue lines; empty when no derivation is possible."""
    if mechanism_type == "symbol_lock":
        symbols = [str(s) for s in (params.get("symbols") or []) if str(s)]
        if not symbols or not answer:
            return []
        numbers = _digits_for_symbols(symbols)
        if any(str(value) not in numbers for value in answer):
            return []
        legend = _quoted_map([(symbol, numbers[symbol]) for symbol in symbols])
        code = " → ".join(numbers[str(value)] for value in answer)
        # Keep the clue short enough for the 800px mechanism hint area.
        return [f"锁旁图例：{legend}", f"刻痕顺序：{code}"]

    if mechanism_type == "switch_sequence":
        switches = [s for s in (params.get("switches") or []) if isinstance(s, dict)]
        if not switches or not answer:
            return []
        glyphs = _symbol_for_switches(switches, len(switches))
        labels = [
            str(s.get("label") or s.get("id") or "")
            for s in switches
        ]
        legend = _quoted_map(
            [
                (label, glyphs.get(str(s.get("id") or ""), "?"))
                for s, label in zip(switches, labels)
                if label
            ]
        )
        # The order is presented as glyphs, never as the raw switch labels.
        encoded = []
        for value in answer:
            glyph = glyphs.get(str(value))
            if glyph is None:
                return []
            encoded.append(glyph)
        if not legend:
            return []
        return [f"闸旁图例：{legend}", f"刻痕顺序：{' → '.join(encoded)}"]

    if mechanism_type == "slider":
        try:
            low = float(params["min"])
            high = float(params["max"])
            step = float(params["step"])
            value = float(answer[0]) if answer else 0.0
        except (KeyError, TypeError, ValueError, IndexError):
            return []
        if not (high > low and step > 0):
            return []
        raw_steps = (value - low) / step
        if abs(raw_steps - round(raw_steps)) > 0.001:
            return []
        from_min = int(round(raw_steps))
        from_max = int(round((high - value) / step))
        if from_min <= from_max and from_min > 0:
            return [f"刻度盘下刻着：从最小值向上 {from_min} 格。"]
        if from_max > 0:
            return [f"刻度盘下刻着：从最大值向下 {from_max} 格。"]
        if from_min > 0:
            return [f"刻度盘下刻着：从最小值向上 {from_min} 格。"]
        return []

    return []
