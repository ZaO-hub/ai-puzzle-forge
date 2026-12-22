"""Puzzle bank: versioned, standalone mechanism puzzles with difficulty tiers.

The bank decouples a puzzle from a room. A room only provides a theme and a
container; the runtime asks the bank for puzzles that fit the player's current
difficulty. This module is framework-free so the content validator, the
night generator and the HTTP layer all share one source of truth.
"""

from __future__ import annotations

import copy
import hashlib
import json
import re
import secrets
from pathlib import Path
from typing import Any, Iterable

from .nightgen import clues
from .nightgen import mirror

DEFAULT_BANK_PATH = Path(__file__).resolve().parents[2] / "content" / "puzzle-bank.json"
VALID_MECHANISM_TYPES = ("mirror_light", "switch_sequence", "symbol_lock", "slider")
VALID_DIFFICULTIES = tuple(range(1, 7))
DESIGN_FIELDS = (
    "family",
    "aha_type",
    "operators",
    "catch",
    "assumption",
    "revelation",
    "decoy",
    "inspiration",
    "difficulty_reason",
)
HINT_KINDS = ("direction", "relation", "one_step")


def _text(value: Any) -> str:
    return str(value or "").strip()


def _numeric(value: Any) -> float | None:
    if isinstance(value, bool):
        return None
    try:
        return float(value)
    except (TypeError, ValueError):
        return None


def validate_mechanism(mechanism_type: str, params: Any, answer: Any) -> list[str]:
    """Validate one standalone mechanism against the SceneScript contract."""
    errors: list[str] = []
    if mechanism_type not in VALID_MECHANISM_TYPES:
        return [f"unsupported mechanism_type: {mechanism_type!r}"]
    if not isinstance(params, dict):
        return ["params must be an object"]
    if not isinstance(answer, list) or not answer:
        return ["answer must be a non-empty list"]
    answer_values = [str(value) for value in answer]

    if mechanism_type == "mirror_light":
        errors.extend(mirror.validate_params(params, answer_values))
        return errors

    if mechanism_type == "symbol_lock":
        slots = params.get("slots")
        symbols = params.get("symbols")
        if not isinstance(slots, int) or isinstance(slots, bool) or slots <= 0:
            errors.append("slots must be a positive integer")
        if not isinstance(symbols, list) or not symbols:
            errors.append("symbols must be a non-empty list")
            symbols = []
        elif any(not isinstance(symbol, str) or not symbol.strip() for symbol in symbols):
            errors.append("symbols must contain non-empty strings")
        if len(set(map(str, symbols))) != len(symbols):
            errors.append("symbols must be unique")
        if isinstance(slots, int) and slots > 0 and len(answer_values) != slots:
            errors.append(f"answer length must equal slots ({slots})")
        if any(value not in {str(symbol) for symbol in symbols} for value in answer_values):
            errors.append("answer contains a symbol outside params.symbols")
        return errors

    if mechanism_type == "switch_sequence":
        switches = params.get("switches")
        if not isinstance(switches, list) or not switches:
            errors.append("switches must be a non-empty list")
            switches = []
        ids: list[str] = []
        for index, switch in enumerate(switches):
            if not isinstance(switch, dict):
                errors.append(f"switches[{index}] must be an object")
                continue
            switch_id = _text(switch.get("id"))
            if not switch_id:
                errors.append(f"switches[{index}].id is required")
            else:
                ids.append(switch_id)
            if not _text(switch.get("label")):
                errors.append(f"switches[{index}].label is required")
        if len(set(ids)) != len(ids):
            errors.append("switch ids must be unique")
        length = params.get("length")
        if not isinstance(length, int) or isinstance(length, bool) or length <= 0:
            errors.append("length must be a positive integer")
        elif len(answer_values) != length:
            errors.append(f"answer length must equal length ({length})")
        if any(value not in ids for value in answer_values):
            errors.append("answer contains an unknown switch id")
        return errors

    # slider
    low, high, step = (_numeric(params.get(key)) for key in ("min", "max", "step"))
    if low is None or high is None or step is None:
        errors.append("slider needs numeric min/max/step")
        return errors
    if high <= low:
        errors.append("slider requires min < max")
    if step <= 0:
        errors.append("slider requires step > 0")
    if len(answer_values) != 1:
        errors.append("slider answer must contain exactly one value")
        return errors
    value = _numeric(answer_values[0])
    if value is None:
        errors.append("slider answer must be numeric")
        return errors
    if value < low or value > high:
        errors.append("slider answer is outside min..max")
    elif step > 0 and abs((value - low) / step - round((value - low) / step)) > 1e-6:
        errors.append("slider answer is not on a step boundary")
    return errors


def _display_answer(mechanism_type: str, params: dict[str, Any], answer: list[str]) -> list[str]:
    """Human-readable answer tokens, used for leak checks on hints and clues."""
    if mechanism_type == "switch_sequence":
        labels = {
            str(switch.get("id")): _text(switch.get("label")) or str(switch.get("id"))
            for switch in (params.get("switches") or [])
            if isinstance(switch, dict)
        }
        return [labels.get(str(value), str(value)) for value in answer]
    return [str(value) for value in answer]


def _leak_strings(tokens: list[str]) -> list[str]:
    if len(tokens) < 2:
        return []
    return ["".join(tokens), "→".join(tokens), " → ".join(tokens), ",".join(tokens)]


_SEPARATORS = re.compile(r"[\s、，,。.;；:：→\-—>]+")


def _text_leaks_answer(text: str, tokens: list[str]) -> bool:
    """Detect a full answer even when clue prose separates its tokens."""
    beats = _leak_strings(tokens)
    if not beats:
        return False
    compact_text = _SEPARATORS.sub("", text)
    return any(
        beat in text or _SEPARATORS.sub("", beat) in compact_text
        for beat in beats
        if beat
    )


def mechanism_clue(mechanism_type: str, params: dict[str, Any], answer: list[str]) -> list[str]:
    """Clue lines shown next to the panel when the puzzle is drawn standalone."""
    if mechanism_type == "mirror_light":
        return []
    return clues.build_mechanism_clue(mechanism_type, params, answer)


def _canonical(value: Any) -> str:
    return json.dumps(value, ensure_ascii=False, sort_keys=True, separators=(",", ":"))


class PuzzleBank:
    """Loaded puzzle bank plus deterministic draw helpers."""

    def __init__(self, path: str | Path | None = None, payload: dict[str, Any] | None = None) -> None:
        self.path = Path(path) if path else DEFAULT_BANK_PATH
        if payload is None:
            data = json.loads(self.path.read_text(encoding="utf-8"))
            if not isinstance(data, dict):
                raise ValueError(f"puzzle bank must be a JSON object: {self.path}")
            payload = data
        self.payload = payload
        self.rooms: dict[str, dict[str, Any]] = (
            payload.get("room_profiles") if isinstance(payload.get("room_profiles"), dict) else {}
        )
        raw_puzzles = payload.get("puzzles")
        self.puzzles: list[dict[str, Any]] = (
            [item for item in raw_puzzles if isinstance(item, dict)] if isinstance(raw_puzzles, list) else []
        )

    # ------------------------------------------------------------------ basics
    @property
    def bank_id(self) -> str:
        return _text(self.payload.get("bank_id"))

    @property
    def target_size(self) -> int:
        try:
            return int(self.payload.get("target_size") or 0)
        except (TypeError, ValueError):
            return 0

    @property
    def difficulty_scale(self) -> list[int]:
        raw = self.payload.get("difficulty_scale") or list(VALID_DIFFICULTIES)
        return [int(value) for value in raw if isinstance(value, int)]

    def get(self, puzzle_id: str) -> dict[str, Any] | None:
        for puzzle in self.puzzles:
            if _text(puzzle.get("id")) == puzzle_id:
                return puzzle
        return None

    def room_exists(self, room: str) -> bool:
        return room in self.rooms

    def validate(self) -> list[str]:
        """Return all content errors. An empty list means the bank is drawable."""
        errors: list[str] = []
        if self.payload.get("schema_version") != 1:
            errors.append("schema_version must be 1")
        if not self.bank_id:
            errors.append("bank_id is required")
        if not str(self.payload.get("display_name") or "").strip():
            errors.append("display_name is required")
        if self.target_size < 1:
            errors.append("target_size must be a positive integer")
        scale = self.payload.get("difficulty_scale")
        if not isinstance(scale, list) or not scale or any(
            not isinstance(value, int) or value not in VALID_DIFFICULTIES for value in scale
        ):
            errors.append("difficulty_scale must be a non-empty subset of 1..6")
        if not self.rooms:
            errors.append("room_profiles must not be empty")
        for room_id, profile in self.rooms.items():
            if not isinstance(profile, dict):
                errors.append(f"room_profiles[{room_id}] must be an object")
                continue
            if not _text(profile.get("name")):
                errors.append(f"room_profiles[{room_id}].name is required")
            slots = profile.get("slot_count")
            if not isinstance(slots, int) or isinstance(slots, bool) or not 1 <= slots <= 4:
                errors.append(f"room_profiles[{room_id}].slot_count must be 1..4")

        seen_ids: set[str] = set()
        seen_signatures: dict[str, str] = {}
        for index, puzzle in enumerate(self.puzzles):
            pid = _text(puzzle.get("id"))
            label = pid or f"puzzles[{index}]"
            if not pid:
                errors.append("puzzles[{}].id is required".format(index))
            elif pid in seen_ids:
                errors.append(f"{label}: duplicate puzzle id")
            seen_ids.add(pid)
            if not _text(puzzle.get("title")):
                errors.append(f"{label}: title is required")
            mechanism_type = _text(puzzle.get("mechanism_type"))
            difficulty = puzzle.get("difficulty")
            if not isinstance(difficulty, int) or isinstance(difficulty, bool) or difficulty not in VALID_DIFFICULTIES:
                errors.append(f"{label}: difficulty must be one of 1..6")
                difficulty = 0
            rooms = puzzle.get("rooms")
            if not isinstance(rooms, list) or not rooms:
                errors.append(f"{label}: rooms must be a non-empty list")
                rooms = []
            for room in rooms:
                if room not in self.rooms:
                    errors.append(f"{label}: unknown room {room!r}")
            params = puzzle.get("params")
            answer = puzzle.get("answer")
            mechanism_errors = validate_mechanism(mechanism_type, params, answer)
            for message in mechanism_errors:
                errors.append(f"{label}: {message}")
            if mechanism_errors or not isinstance(params, dict) or not isinstance(answer, list):
                continue
            answer_values = [str(value) for value in answer]

            estimated = puzzle.get("estimated_seconds")
            if not isinstance(estimated, int) or isinstance(estimated, bool) or estimated <= 0:
                errors.append(f"{label}: estimated_seconds must be a positive integer")
            tags = puzzle.get("tags")
            if not isinstance(tags, list) or not tags or any(not isinstance(tag, str) or not tag.strip() for tag in tags):
                errors.append(f"{label}: tags must be a non-empty list of strings")

            ladder = puzzle.get("hint_ladder")
            if not isinstance(ladder, list) or len(ladder) < 3:
                errors.append(f"{label}: hint_ladder needs at least 3 levels")
            else:
                levels = [entry.get("level") for entry in ladder if isinstance(entry, dict)]
                if not all(level in levels for level in (1, 2, 3)):
                    errors.append(f"{label}: hint_ladder must cover levels 1, 2 and 3")
                for entry in ladder:
                    if not isinstance(entry, dict):
                        errors.append(f"{label}: hint_ladder entries must be objects")
                        continue
                    if not _text(entry.get("text")):
                        errors.append(f"{label}: hint_ladder level {entry.get('level')} is empty")
                    if entry.get("kind") not in HINT_KINDS:
                        errors.append(f"{label}: hint kind must be one of {HINT_KINDS}")
                display_tokens = _display_answer(mechanism_type, params, answer_values)
                for entry in ladder:
                    if not isinstance(entry, dict) or entry.get("level") not in (1, 2):
                        continue
                    text = str(entry.get("text") or "")
                    if _text_leaks_answer(text, display_tokens):
                        errors.append(f"{label}: hint level {entry.get('level')} leaks the full answer")

            design = puzzle.get("design")
            if not isinstance(design, dict):
                errors.append(f"{label}: design must be an object")
            else:
                for field in DESIGN_FIELDS:
                    if field == "operators":
                        operators = design.get(field)
                        if not isinstance(operators, list) or not operators:
                            errors.append(f"{label}: design.operators must be a non-empty list")
                    elif not _text(design.get(field)):
                        errors.append(f"{label}: design.{field} is required")
            modes = puzzle.get("failure_modes")
            distinct_modes = {_text(mode) for mode in modes if _text(mode)} if isinstance(modes, list) else set()
            if len(distinct_modes) < 2:
                errors.append(f"{label}: failure_modes needs at least two distinct causes")

            custom_clue = puzzle.get("clue")
            if custom_clue is not None:
                if not isinstance(custom_clue, list) or not custom_clue or any(
                    not isinstance(line, str) or not line.strip() for line in custom_clue
                ):
                    errors.append(f"{label}: clue must be a non-empty string list")
                else:
                    raw_answer = "".join(answer_values)
                    display_tokens = _display_answer(mechanism_type, params, answer_values)
                    for line in custom_clue:
                        if len(answer_values) >= 2 and (
                            raw_answer in line or _text_leaks_answer(line, display_tokens)
                        ):
                            errors.append(f"{label}: custom clue leaks the full answer")

            signature = _canonical(
                {
                    "mechanism_type": mechanism_type,
                    "params": params,
                    "answer": answer_values,
                }
            )
            if signature in seen_signatures:
                errors.append(
                    f"{label}: duplicates puzzle {seen_signatures[signature]} (same type, params and answer)"
                )
            else:
                seen_signatures[signature] = pid or f"puzzles[{index}]"
        return errors

    def summary(self) -> dict[str, Any]:
        by_difficulty = {str(level): 0 for level in VALID_DIFFICULTIES}
        by_type = {mechanism_type: 0 for mechanism_type in VALID_MECHANISM_TYPES}
        for puzzle in self.puzzles:
            difficulty = puzzle.get("difficulty")
            if isinstance(difficulty, int) and str(difficulty) in by_difficulty:
                by_difficulty[str(difficulty)] += 1
            mechanism_type = _text(puzzle.get("mechanism_type"))
            if mechanism_type in by_type:
                by_type[mechanism_type] += 1
        return {
            "schema_version": self.payload.get("schema_version"),
            "bank_id": self.bank_id,
            "display_name": self.payload.get("display_name"),
            "target_size": self.target_size,
            "current_size": len(self.puzzles),
            "remaining_to_target": max(0, self.target_size - len(self.puzzles)),
            "counts_by_difficulty": by_difficulty,
            "counts_by_mechanism_type": by_type,
        }

    def serialize(self, puzzle: dict[str, Any]) -> dict[str, Any]:
        """Return a detached runtime entry with the derived clue attached."""
        result = copy.deepcopy(puzzle)
        mechanism_type = _text(result.get("mechanism_type"))
        params = result.get("params") if isinstance(result.get("params"), dict) else {}
        answer = [str(value) for value in (result.get("answer") or [])]
        custom = result.get("clue")
        if isinstance(custom, list) and custom:
            result["clue"] = [str(line) for line in custom]
        else:
            result["clue"] = mechanism_clue(mechanism_type, params, answer)
        result["mechanism"] = {
            "type": mechanism_type,
            "params": copy.deepcopy(params),
            "answer": list(answer),
            "clue": list(result["clue"]),
        }
        return result

    def filter(
        self,
        *,
        difficulty: int | None = None,
        room: str | None = None,
        mechanism_type: str | None = None,
        tag: str | None = None,
    ) -> list[dict[str, Any]]:
        result: list[dict[str, Any]] = []
        for puzzle in self.puzzles:
            if difficulty is not None and puzzle.get("difficulty") != difficulty:
                continue
            if room is not None and room not in (puzzle.get("rooms") or []):
                continue
            if mechanism_type is not None and puzzle.get("mechanism_type") != mechanism_type:
                continue
            if tag is not None and tag not in (puzzle.get("tags") or []):
                continue
            result.append(puzzle)
        return result

    # -------------------------------------------------------------------- draw
    @staticmethod
    def _ranked(puzzles: Iterable[dict[str, Any]], seed: str) -> list[dict[str, Any]]:
        def key(puzzle: dict[str, Any]) -> tuple[int, str]:
            digest = hashlib.sha256(f"{seed}:{puzzle.get('id')}".encode("utf-8")).digest()
            return int.from_bytes(digest[:8], "big"), str(puzzle.get("id"))

        return sorted(puzzles, key=key)

    def draw(
        self,
        *,
        player_level: int,
        room: str | None = None,
        mechanism_type: str | None = None,
        count: int = 1,
        exclude_ids: Iterable[str] | None = None,
        seed: str | None = None,
        diversify: bool = True,
        fallback: bool = True,
    ) -> dict[str, Any]:
        """Draw up to ``count`` distinct puzzles for a player level.

        Exact difficulty matches are always preferred. With ``fallback=True``
        the bank widens to the nearest levels only when the exact group cannot
        satisfy the request. The selected IDs are removed from the candidate
        pool first; if the whole pool is exhausted, reuse is allowed and
        reported explicitly so callers can tell freshness from fallback.
        """
        if player_level not in VALID_DIFFICULTIES:
            raise ValueError(f"player_level must be one of {VALID_DIFFICULTIES}")
        if count < 1:
            raise ValueError("count must be at least 1")
        if room is not None and room not in self.rooms:
            raise KeyError(f"unknown room: {room}")
        if mechanism_type is not None and mechanism_type not in VALID_MECHANISM_TYPES:
            raise ValueError(f"unknown mechanism_type: {mechanism_type}")
        if seed is None:
            seed = secrets.token_hex(16)
        seed = str(seed)
        excluded = {str(value) for value in (exclude_ids or []) if str(value)}

        base = [
            puzzle
            for puzzle in self.puzzles
            if puzzle.get("difficulty") in VALID_DIFFICULTIES
            and (room is None or room in (puzzle.get("rooms") or []))
            and (mechanism_type is None or puzzle.get("mechanism_type") == mechanism_type)
        ]
        difficulty_groups: list[int] = [player_level]
        if fallback:
            difficulty_groups = sorted(
                VALID_DIFFICULTIES,
                key=lambda level: (abs(level - player_level), level),
            )

        selected: list[dict[str, Any]] = []
        selected_ids: set[str] = set()
        exact_only = True
        reused_excluded = False
        available_exact = len(
            [puzzle for puzzle in base if puzzle.get("difficulty") == player_level]
        )

        def add_from_group(group: list[dict[str, Any]], *, allow_excluded: bool) -> bool:
            nonlocal exact_only, reused_excluded
            ranked = self._ranked(group, seed)
            if diversify:
                used_types = {
                    str(puzzle.get("mechanism_type"))
                    for puzzle in selected
                }
                for puzzle in ranked:
                    if len(selected) >= count:
                        break
                    puzzle_id = str(puzzle.get("id"))
                    if puzzle_id in selected_ids:
                        continue
                    if not allow_excluded and puzzle_id in excluded:
                        continue
                    if str(puzzle.get("mechanism_type")) in used_types:
                        continue
                    selected.append(puzzle)
                    selected_ids.add(puzzle_id)
                    used_types.add(str(puzzle.get("mechanism_type")))
                    if puzzle_id in excluded:
                        reused_excluded = True
                    if puzzle.get("difficulty") != player_level:
                        exact_only = False
                # Fill remaining slots with duplicates of mechanism type.
                for puzzle in ranked:
                    if len(selected) >= count:
                        break
                    puzzle_id = str(puzzle.get("id"))
                    if puzzle_id in selected_ids:
                        continue
                    if not allow_excluded and puzzle_id in excluded:
                        continue
                    selected.append(puzzle)
                    selected_ids.add(puzzle_id)
                    if puzzle_id in excluded:
                        reused_excluded = True
                    if puzzle.get("difficulty") != player_level:
                        exact_only = False
                return True
            for puzzle in ranked:
                if len(selected) >= count:
                    break
                puzzle_id = str(puzzle.get("id"))
                if puzzle_id in selected_ids:
                    continue
                if not allow_excluded and puzzle_id in excluded:
                    continue
                selected.append(puzzle)
                selected_ids.add(puzzle_id)
                if puzzle_id in excluded:
                    reused_excluded = True
                if puzzle.get("difficulty") != player_level:
                    exact_only = False
            return True

        for level in difficulty_groups:
            if len(selected) >= count:
                break
            group = [puzzle for puzzle in base if puzzle.get("difficulty") == level]
            if not group:
                continue
            add_from_group(group, allow_excluded=False)

        # All matching puzzles were recently used. Reuse is preferable to
        # returning nothing; the response marks it so a caller can expand the
        # pool later.
        if len(selected) < count:
            for level in difficulty_groups:
                if len(selected) >= count:
                    break
                group = [puzzle for puzzle in base if puzzle.get("difficulty") == level]
                if not group:
                    continue
                add_from_group(group, allow_excluded=True)

        return {
            "bank_id": self.bank_id,
            "player_level": player_level,
            "exact_difficulty": exact_only and all(
                puzzle.get("difficulty") == player_level for puzzle in selected
            ),
            "seed": seed,
            "room": room,
            "mechanism_type": mechanism_type,
            "requested_count": count,
            "returned": len(selected),
            "shortfall": max(0, count - len(selected)),
            "available_at_level": available_exact,
            "reused_excluded": reused_excluded,
            "puzzles": [self.serialize(puzzle) for puzzle in selected],
        }

    def room_distribution(
        self,
        *,
        room: str,
        player_level: int,
        count: int | None = None,
        exclude_ids: Iterable[str] | None = None,
        seed: str | None = None,
        fallback: bool = True,
    ) -> dict[str, Any]:
        if room not in self.rooms:
            raise KeyError(f"unknown room: {room}")
        profile = self.rooms.get(room) or {}
        default_count = int(profile.get("slot_count") or 1)
        requested = default_count if count is None else int(count)
        result = self.draw(
            player_level=player_level,
            room=room,
            count=requested,
            exclude_ids=exclude_ids,
            seed=seed,
            diversify=True,
            fallback=fallback,
        )
        result.update(
            {
                "room": room,
                "room_name": profile.get("name"),
                "slot_count": default_count,
                "requested_count": requested,
                "mechanism_mix": [
                    str(puzzle.get("mechanism_type")) for puzzle in result["puzzles"]
                ],
                "difficulty_mix": [puzzle.get("difficulty") for puzzle in result["puzzles"]],
            }
        )
        return result

    def game_mechanism(
        self,
        puzzle_id: str,
        *,
        mechanism_id: str,
        label: str | None = None,
        reward: dict[str, Any] | None = None,
        reject_message: str | None = None,
    ) -> dict[str, Any] | None:
        """Convert a bank entry to a SceneScript mechanism after a draw."""
        puzzle = self.get(puzzle_id)
        if puzzle is None:
            return None
        result: dict[str, Any] = {
            "id": mechanism_id,
            "type": str(puzzle.get("mechanism_type") or ""),
            "params": copy.deepcopy(puzzle.get("params") or {}),
            "answer": [str(value) for value in (puzzle.get("answer") or [])],
            "clue": mechanism_clue(
                str(puzzle.get("mechanism_type") or ""),
                puzzle.get("params") or {},
                [str(value) for value in (puzzle.get("answer") or [])],
            ),
            "reward": copy.deepcopy(reward or {"flags": [], "items": [], "message": "机关解开了。"}),
            "reject_message": reject_message or "机关没有反应，答案不对。",
            "puzzle_id": str(puzzle.get("id")),
            "difficulty": puzzle.get("difficulty"),
        }
        if label:
            result["label"] = label
        if isinstance(puzzle.get("clue"), list) and puzzle["clue"]:
            result["clue"] = list(puzzle["clue"])
        return result
