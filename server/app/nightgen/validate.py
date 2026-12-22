"""M4 validation: fills schema, SceneScript structure, BFS solver, leak/difficulty checks."""

from __future__ import annotations

import re
from collections import deque
from dataclasses import dataclass, field
from typing import Any

from . import mirror
from .templates import _domain, get_fill

VALID_OPS = {"give_item", "consume_item", "consume_selected", "set_flag", "clear_flag", "message", "add_clue"}
VALID_KINDS = {"pickup", "use_target", "mechanism", "inspect", "goal"}
VALID_MECHANISMS = {"symbol_lock", "switch_sequence", "slider", "mirror_light"}
VALID_SHAPES = {"rect", "circle", "glyph", "glow"}
COLOR_RE = re.compile(r"^#(?:[0-9a-fA-F]{6}|[0-9a-fA-F]{8})$")


@dataclass
class ValidationReport:
    errors: list[str] = field(default_factory=list)
    warnings: list[str] = field(default_factory=list)
    stats: dict[str, Any] = field(default_factory=dict)

    @property
    def ok(self) -> bool:
        return not self.errors

    def error(self, code: str, message: str) -> None:
        self.errors.append(f"{code}: {message}")

    def warning(self, code: str, message: str) -> None:
        self.warnings.append(f"{code}: {message}")

    def to_dict(self) -> dict[str, Any]:
        return {"ok": self.ok, "errors": list(self.errors), "warnings": list(self.warnings), "stats": dict(self.stats)}


# --------------------------------------------------------------------- fills
def validate_fills(template: dict[str, Any], fills: dict[str, Any]) -> ValidationReport:
    report = ValidationReport()
    if not isinstance(fills, dict):
        report.error("fills.shape", "fills must be a JSON object")
        return report
    roles = [r for r in (template.get("item_roles") or []) if isinstance(r, dict) and r.get("role")]
    for role in roles:
        path = f"items.{role['role']}"
        try:
            value = get_fill(fills, path)
        except KeyError:
            report.error("fills.missing", f"missing required slot: {path}")
            continue
        choices = role.get("label_choices") or []
        if not isinstance(value, str) or not value.strip():
            report.error("fills.type", f"{path} must be a non-empty string")
        elif choices and value not in choices:
            report.error("fills.domain", f"{path}={value!r} is not in {choices}")
    for name, descriptor in (template.get("variable_slots") or {}).items():
        if not isinstance(descriptor, dict) or not descriptor.get("type"):
            continue
        kind = descriptor["type"]
        try:
            value = get_fill(fills, name)
        except KeyError:
            report.error("fills.missing", f"missing required slot: {name}")
            continue
        if kind == "text":
            if not isinstance(value, str) or not value.strip():
                report.error("fills.type", f"{name} must be a non-empty string")
            elif len(value) > int(descriptor.get("max_len", 10**9)):
                report.error("fills.length", f"{name} exceeds max_len={descriptor['max_len']} ({len(value)})")
        elif kind == "enum":
            choices = descriptor.get("choices") or []
            if value not in choices:
                report.error("fills.domain", f"{name}={value!r} is not in {choices}")
        elif kind == "integer":
            if isinstance(value, bool) or not isinstance(value, int):
                report.error("fills.type", f"{name} must be an integer")
            elif not int(descriptor["min"]) <= value <= int(descriptor["max"]):
                report.error("fills.range", f"{name}={value} outside [{descriptor['min']}, {descriptor['max']}]")
        elif kind == "sequence":
            domain = _domain(template, descriptor)
            length = int(descriptor.get("length", 0))
            if not isinstance(value, list):
                report.error("fills.type", f"{name} must be a list")
            else:
                if len(value) != length:
                    report.error("fills.length", f"{name} must have length {length}, got {len(value)}")
                if any(not isinstance(item, str) or item not in domain for item in value):
                    report.error("fills.domain", f"{name} contains a value outside its domain {domain}")
                if descriptor.get("unique", True) and len(set(map(str, value))) != len(value):
                    report.error("fills.unique", f"{name} must not contain duplicates")
    return report


# ----------------------------------------------------------------- structure
def _visible(requires: list[str] | None, forbids: list[str] | None, flags: frozenset[str]) -> bool:
    for flag in requires or []:
        if flag not in flags:
            return False
    for flag in forbids or []:
        if flag in flags:
            return False
    return True


def _apply_effects(
    effects: list[dict[str, Any]] | None,
    flags: frozenset[str],
    inventory: tuple[str, ...],
    selected: str | None = None,
) -> tuple[frozenset[str], tuple[str, ...]]:
    new_flags = set(flags)
    items = list(inventory)
    for effect in effects or []:
        if not isinstance(effect, dict):
            continue
        op = effect.get("op")
        if op == "give_item":
            item = effect.get("item")
            if item and item not in items:
                items.append(str(item))
        elif op == "consume_item":
            item = effect.get("item")
            if item in items:
                items.remove(str(item))
        elif op == "consume_selected":
            if selected and selected in items:
                items.remove(selected)
        elif op == "set_flag":
            if effect.get("flag"):
                new_flags.add(str(effect["flag"]))
        elif op == "clear_flag":
            new_flags.discard(str(effect.get("flag")))
    return frozenset(new_flags), tuple(sorted(items))


def solve_bfs(script: dict[str, Any], max_states: int = 6000) -> tuple[bool, int, int]:
    """Return (solved, shortest_steps, states_explored)."""
    goals = [str(g) for g in (script.get("goals") or []) if g]
    if not goals:
        return False, 0, 0
    rooms = script.get("rooms") or []
    mechanisms = {
        str(m.get("id")): m
        for m in (script.get("mechanisms") or [])
        if isinstance(m, dict) and m.get("id")
    }
    hotspots = []
    for room in rooms:
        for hotspot in (room or {}).get("hotspots") or []:
            if isinstance(hotspot, dict):
                hotspots.append(hotspot)

    start = (frozenset(), tuple())
    goal_set = frozenset(goals)
    if goal_set.issubset(start[0]):
        return True, 0, 0
    queue: deque[tuple[frozenset[str], tuple[str, ...], int]] = deque([(start[0], start[1], 0)])
    visited = {start}
    explored = 0

    while queue and explored < max_states:
        flags, inventory, steps = queue.popleft()
        explored += 1
        next_states: list[tuple[frozenset[str], tuple[str, ...]]] = []
        for hotspot in hotspots:
            if not _visible(hotspot.get("requires"), hotspot.get("forbids"), flags):
                continue
            kind = hotspot.get("kind")
            if kind == "mechanism":
                mechanism = mechanisms.get(str(hotspot.get("mechanism_id")))
                if not mechanism:
                    continue
                reward = mechanism.get("reward") or {}
                new_flags = set(flags)
                items = list(inventory)
                for flag in reward.get("flags") or []:
                    new_flags.add(str(flag))
                for item in reward.get("items") or []:
                    if item not in items:
                        items.append(str(item))
                next_states.append((frozenset(new_flags), tuple(sorted(items))))
            elif kind == "use_target":
                candidates: list[str | None] = [None] + list(inventory)
                for candidate in candidates:
                    for rule in hotspot.get("rules") or []:
                        if not isinstance(rule, dict):
                            continue
                        if not _visible(rule.get("requires"), rule.get("forbids"), flags):
                            continue
                        accepts = [str(a) for a in (rule.get("accepts") or [])]
                        if accepts and (candidate is None or candidate not in accepts):
                            continue
                        next_states.append(_apply_effects(rule.get("effects"), flags, inventory, candidate))
                        break
            else:
                next_states.append(_apply_effects(hotspot.get("effects"), flags, inventory, None))

        for new_flags, new_inventory in next_states:
            state = (new_flags, new_inventory)
            if state in visited:
                continue
            if goal_set.issubset(new_flags):
                return True, steps + 1, explored
            visited.add(state)
            queue.append((new_flags, new_inventory, steps + 1))
    return False, 0, explored


def validate_scene_script(script: dict[str, Any]) -> ValidationReport:
    report = ValidationReport()
    if not isinstance(script, dict):
        report.error("script.shape", "script must be a JSON object")
        return report
    if script.get("schema_version") != 1:
        report.error("schema_version", "schema_version must be 1")
    if not str(script.get("script_id") or "").strip():
        report.error("script_id", "script_id is required")
    if not str(script.get("template_id") or "").strip():
        report.error("template_id", "template_id is required")
    goals = [str(g) for g in (script.get("goals") or []) if str(g).strip()]
    if not goals:
        report.error("goals.empty", "goals must not be empty")
    if len(set(goals)) != len(goals):
        report.error("goals.duplicate", "goals contains duplicates")

    items = script.get("items") or []
    item_ids: set[str] = set()
    for item in items:
        if not isinstance(item, dict):
            report.error("item.shape", "items entries must be objects")
            continue
        item_id = str(item.get("id") or "")
        if not item_id:
            report.error("item.id", "item id is required")
        elif item_id in item_ids:
            report.error("item.duplicate", f"duplicate item id: {item_id}")
        item_ids.add(item_id)
        if not str(item.get("label") or "").strip():
            report.error("item.label", f"item {item_id} has an empty label")

    clue_ids: set[str] = set()
    clue_producers: set[str] = set()
    clue_mechanism_refs: list[tuple[str, str]] = []
    clues = script.get("clues") or []
    if not isinstance(clues, list):
        report.error("clue.shape", "clues must be a list")
        clues = []
    for index, clue in enumerate(clues):
        if not isinstance(clue, dict):
            report.error("clue.shape", f"clues[{index}] must be an object")
            continue
        clue_id = str(clue.get("id") or "")
        if not clue_id:
            report.error("clue.id", f"clues[{index}].id is required")
        elif clue_id in clue_ids:
            report.error("clue.duplicate", f"duplicate clue id: {clue_id}")
        clue_ids.add(clue_id)
        if not str(clue.get("text") or "").strip():
            report.error("clue.text", f"clue {clue_id or index} has empty text")
        mechanism_id = str(clue.get("mechanism_id") or "")
        if not mechanism_id:
            report.error("clue.mechanism", f"clue {clue_id or index} needs mechanism_id")
        else:
            clue_mechanism_refs.append((clue_id or str(index), mechanism_id))

    mechanisms = script.get("mechanisms") or []
    mechanism_ids: set[str] = set()
    flag_producers: set[str] = set()
    flag_requires: list[str] = []
    flag_forbids: list[str] = []
    answer_strings: list[str] = []
    reward_items: list[str] = []

    def check_effect(effect: Any, location: str) -> None:
        if not isinstance(effect, dict):
            report.error("effect.shape", f"{location}: effect must be an object")
            return
        op = effect.get("op")
        if op not in VALID_OPS:
            report.error("effect.op", f"{location}: unsupported op {op!r}")
            return
        if op in {"give_item", "consume_item"}:
            item = str(effect.get("item") or "")
            if not item:
                report.error("effect.item", f"{location}: {op} needs item")
            elif item not in item_ids:
                report.error("effect.item_unknown", f"{location}: unknown item {item}")
        elif op in {"set_flag", "clear_flag"}:
            if not str(effect.get("flag") or ""):
                report.error("effect.flag", f"{location}: {op} needs flag")
            elif op == "set_flag":
                flag_producers.add(str(effect["flag"]))
        elif op == "message" and not str(effect.get("text") or "").strip():
            report.warning("effect.message_empty", f"{location}: message text is empty")
        elif op == "add_clue":
            clue_id = str(effect.get("clue") or "")
            if not clue_id:
                report.error("effect.clue", f"{location}: add_clue needs clue")
            elif clue_id not in clue_ids:
                report.error("effect.clue_unknown", f"{location}: unknown clue {clue_id}")
            else:
                clue_producers.add(clue_id)

    def check_visual(visual: Any, location: str) -> None:
        if visual is None:
            return
        if not isinstance(visual, dict):
            report.error("visual.shape", f"{location}: visual must be an object")
            return
        for part in [visual] + list(visual.get("parts") or []):
            if not isinstance(part, dict):
                report.error("visual.shape", f"{location}: visual part must be an object")
                continue
            shape = part.get("shape")
            if shape is not None and shape not in VALID_SHAPES:
                report.error("visual.shape", f"{location}: unsupported shape {shape!r}")
            color = part.get("color")
            if color and not COLOR_RE.match(str(color)):
                report.error("visual.color", f"{location}: color must be #RRGGBB or #RRGGBBAA")
            if part is not visual and part.get("offset") is not None:
                offset = part.get("offset")
                if not (isinstance(offset, list) and len(offset) == 2):
                    report.error("visual.parts", f"{location}: part.offset must be [x,y]")
            if part is not visual and part.get("size") is not None:
                size = part.get("size")
                if not (isinstance(size, list) and len(size) == 2 and size[0] > 0 and size[1] > 0):
                    report.error("visual.parts", f"{location}: part.size must be [w,h]")

    for mechanism in mechanisms:
        if not isinstance(mechanism, dict):
            report.error("mechanism.shape", "mechanisms entries must be objects")
            continue
        mech_id = str(mechanism.get("id") or "")
        if not mech_id:
            report.error("mechanism.id", "mechanism id is required")
        elif mech_id in mechanism_ids:
            report.error("mechanism.duplicate", f"duplicate mechanism id: {mech_id}")
        mechanism_ids.add(mech_id)
        mech_type = mechanism.get("type")
        if mech_type not in VALID_MECHANISMS:
            report.error("mechanism.type", f"mechanism {mech_id}: unsupported type {mech_type!r}")
        params = mechanism.get("params") or {}
        answer = [str(a) for a in (mechanism.get("answer") or [])]
        if not isinstance(params, dict):
            report.error("mechanism.params", f"mechanism {mech_id}: params must be an object")
            params = {}
        if mech_type == "symbol_lock":
            slots = params.get("slots")
            symbols = params.get("symbols") or []
            if not isinstance(slots, int) or slots <= 0:
                report.error("mechanism.params", f"mechanism {mech_id}: slots must be positive int")
            if not isinstance(symbols, list) or not symbols:
                report.error("mechanism.params", f"mechanism {mech_id}: symbols must be a non-empty list")
            elif any(not isinstance(s, str) or not s for s in symbols):
                report.error("mechanism.params", f"mechanism {mech_id}: symbols must be non-empty strings")
            if len(set(symbols)) != len(symbols):
                report.error("mechanism.params", f"mechanism {mech_id}: symbols must be unique")
            if isinstance(slots, int) and slots > 0 and len(answer) != slots:
                report.error("mechanism.answer", f"mechanism {mech_id}: answer length must equal slots={slots}")
            if any(a not in symbols for a in answer):
                report.error("mechanism.answer", f"mechanism {mech_id}: answer contains a symbol outside params.symbols")
        elif mech_type == "switch_sequence":
            switches = params.get("switches") or []
            switch_ids = []
            for sw in switches:
                if not isinstance(sw, dict) or not sw.get("id"):
                    report.error("mechanism.params", f"mechanism {mech_id}: each switch needs id")
                    continue
                switch_ids.append(str(sw["id"]))
                if not str(sw.get("label") or "").strip():
                    report.error("mechanism.params", f"mechanism {mech_id}: switch {sw['id']} needs label")
            if len(set(switch_ids)) != len(switch_ids):
                report.error("mechanism.params", f"mechanism {mech_id}: switch ids must be unique")
            length = params.get("length")
            if isinstance(length, int) and len(answer) != length:
                report.error("mechanism.answer", f"mechanism {mech_id}: answer length must equal params.length")
            if any(a not in switch_ids for a in answer):
                report.error("mechanism.answer", f"mechanism {mech_id}: answer contains an unknown switch id")
        elif mech_type == "slider":
            lo, hi, step = params.get("min"), params.get("max"), params.get("step")
            if not all(isinstance(v, (int, float)) and not isinstance(v, bool) for v in (lo, hi, step)):
                report.error("mechanism.params", f"mechanism {mech_id}: slider needs numeric min/max/step")
            else:
                if hi <= lo or step <= 0:
                    report.error("mechanism.params", f"mechanism {mech_id}: requires min<max and step>0")
                if len(answer) != 1:
                    report.error("mechanism.answer", f"mechanism {mech_id}: slider answer must be a single value")
                else:
                    try:
                        numeric = float(answer[0])
                    except ValueError:
                        report.error("mechanism.answer", f"mechanism {mech_id}: slider answer must be numeric")
                    else:
                        if not lo <= numeric <= hi:
                            report.error("mechanism.answer", f"mechanism {mech_id}: slider answer {numeric} outside min/max")
        elif mech_type == "mirror_light":
            for message in mirror.validate_params(params, answer):
                report.error("mechanism.mirror", f"mechanism {mech_id}: {message}")

        # Generated clues must not be the raw answer. They should be a
        # transformation (legend/code or relative arithmetic) instead.
        clue = mechanism.get("clue")
        if clue is not None:
            if not isinstance(clue, list) or any(
                not isinstance(line, str) or not line.strip() for line in clue
            ):
                report.error("mechanism.clue", f"mechanism {mech_id}: clue must be a list of non-empty strings")
            elif len(answer) >= 2:
                joined = "".join(answer)
                for line in clue:
                    if joined and joined in line:
                        report.error("mechanism.clue", f"mechanism {mech_id}: clue leaks the raw answer")
        reward = mechanism.get("reward") or {}
        for flag in reward.get("flags") or []:
            if not str(flag).strip():
                report.error("reward.flag", f"mechanism {mech_id}: empty reward flag")
            else:
                flag_producers.add(str(flag))
        for item in reward.get("items") or []:
            reward_items.append(str(item))
            if str(item) not in item_ids:
                report.error("reward.item_unknown", f"mechanism {mech_id}: unknown reward item {item}")
        for value in answer:
            if value:
                answer_strings.append(value)
        if len(answer) >= 2:
            answer_strings.append("".join(answer))

    clue_cards_by_mechanism: dict[str, list[str]] = {}
    for clue_id, mechanism_id in clue_mechanism_refs:
        if mechanism_id not in mechanism_ids:
            report.error(
                "clue.mechanism_unknown",
                f"clue {clue_id} references unknown mechanism {mechanism_id}",
            )
            continue
        clue_cards_by_mechanism.setdefault(mechanism_id, []).append(clue_id)
    for mechanism in mechanisms:
        if not isinstance(mechanism, dict):
            continue
        mechanism_id = str(mechanism.get("id") or "")
        if mechanism_id in clue_cards_by_mechanism and mechanism.get("clue"):
            report.error(
                "mechanism.clue_duplicate",
                f"mechanism {mechanism_id} has both clue cards and inline clue text",
            )

    rooms = script.get("rooms") or []
    if not rooms:
        report.error("rooms.empty", "script must contain at least one room")
    hotspot_ids: set[str] = set()
    actual_hotspots = 0
    actual_distractors = 0
    for room in rooms:
        if not isinstance(room, dict):
            report.error("room.shape", "rooms entries must be objects")
            continue
        if not str(room.get("id") or "").strip():
            report.error("room.id", "room id is required")
        if not str(room.get("name") or "").strip():
            report.error("room.name", "room name is required")
        for hotspot in room.get("hotspots") or []:
            actual_hotspots += 1
            if not isinstance(hotspot, dict):
                report.error("hotspot.shape", "hotspots entries must be objects")
                continue
            hotspot_id = str(hotspot.get("id") or "")
            location = f"hotspot[{hotspot_id or '?'}]"
            if not hotspot_id:
                report.error("hotspot.id", f"{location}: id is required")
            elif hotspot_id in hotspot_ids:
                report.error("hotspot.duplicate", f"{location}: duplicate hotspot id")
            hotspot_ids.add(hotspot_id)
            if hotspot_id.startswith("distractor_"):
                actual_distractors += 1
            kind = hotspot.get("kind")
            if kind not in VALID_KINDS:
                report.error("hotspot.kind", f"{location}: unsupported kind {kind!r}")
            rect = hotspot.get("rect")
            if not (isinstance(rect, list) and len(rect) == 4 and all(isinstance(v, (int, float)) and not isinstance(v, bool) for v in rect)):
                report.error("hotspot.rect", f"{location}: rect must be [x,y,w,h]")
            elif rect[2] <= 0 or rect[3] <= 0 or rect[0] < 0 or rect[1] < 0 or rect[0] + rect[2] > 1.0001 or rect[1] + rect[3] > 1.0001:
                report.error("hotspot.rect", f"{location}: rect outside 0..1")
            check_visual(hotspot.get("visual"), location + ".visual")
            if kind == "pickup":
                item = str(hotspot.get("item") or "")
                if item and item not in item_ids:
                    report.error("hotspot.item", f"{location}: unknown pickup item {item}")
            if kind == "mechanism":
                mech_id = str(hotspot.get("mechanism_id") or "")
                if mech_id not in mechanism_ids:
                    report.error("hotspot.mechanism", f"{location}: unknown mechanism_id {mech_id}")
            for flag in hotspot.get("requires") or []:
                if not str(flag).strip():
                    report.error("hotspot.requires", f"{location}: empty requires flag")
                else:
                    flag_requires.append(str(flag))
            for flag in hotspot.get("forbids") or []:
                if not str(flag).strip():
                    report.error("hotspot.forbids", f"{location}: empty forbids flag")
                else:
                    flag_forbids.append(str(flag))
            for effect in hotspot.get("effects") or []:
                check_effect(effect, f"{location}.effects")
            for rule in hotspot.get("rules") or []:
                if not isinstance(rule, dict):
                    report.error("rule.shape", f"{location}.rules: rule must be an object")
                    continue
                for flag in rule.get("requires") or []:
                    if not str(flag).strip():
                        report.error("rule.requires", f"{location}.rules: empty requires flag")
                    else:
                        flag_requires.append(str(flag))
                for flag in rule.get("forbids") or []:
                    if not str(flag).strip():
                        report.error("rule.forbids", f"{location}.rules: empty forbids flag")
                    else:
                        flag_forbids.append(str(flag))
                for item in rule.get("accepts") or []:
                    if str(item) not in item_ids:
                        report.error("rule.accepts", f"{location}.rules: unknown accepted item {item}")
                for effect in rule.get("effects") or []:
                    check_effect(effect, f"{location}.rules.effects")

    for clue_id in sorted(clue_ids):
        if clue_id not in clue_producers:
            report.error("clue.unproducible", f"clue {clue_id} is never collected by add_clue")

    for goal in goals:
        if goal not in flag_producers:
            report.error("goal.unproducible", f"goal {goal} is never produced by set_flag or mechanism reward")
    for flag in sorted(set(flag_requires)):
        if flag not in flag_producers:
            report.error("flag.requires.unproducible", f"requires flag {flag} is never produced")
    for flag in sorted(set(flag_forbids)):
        if flag not in flag_producers:
            report.warning("flag.forbids.unproducible", f"forbids flag {flag} is never produced")

    # Leak check: intro + first two hints must not contain multi-character answers.
    narrative = script.get("narrative") or {}
    if isinstance(narrative, dict):
        texts_to_check = [("intro", str(narrative.get("intro") or ""))]
        hints = narrative.get("hints") or []
        for index, hint in enumerate(hints[:2]):
            texts_to_check.append((f"hints[{index}]", str(hint or "")))
        for label, text in texts_to_check:
            for answer in answer_strings:
                if len(answer) >= 2 and answer in text:
                    report.error("leak.answer", f"narrative.{label} leaks answer string {answer!r}")

    meta = script.get("meta") or {}
    if not isinstance(meta, dict):
        report.error("meta.shape", "meta must be an object")
        meta = {}
    if meta.get("room_count") != len(rooms):
        report.error("difficulty.room_count", f"meta.room_count={meta.get('room_count')} but actual {len(rooms)}")
    if meta.get("hotspot_count") != actual_hotspots:
        report.error("difficulty.hotspot_count", f"meta.hotspot_count={meta.get('hotspot_count')} but actual {actual_hotspots}")
    if meta.get("distractor_count") != actual_distractors:
        report.error("difficulty.distractor_count", f"meta.distractor_count={meta.get('distractor_count')} but actual {actual_distractors}")
    if not isinstance(meta.get("step_count"), int) or meta.get("step_count") <= 0:
        report.error("difficulty.step_count", "meta.step_count must be a positive int")

    solved, shortest, explored = solve_bfs(script)
    report.stats.update(
        {
            "room_count": len(rooms),
            "hotspot_count": actual_hotspots,
            "distractor_count": actual_distractors,
            "mechanism_count": len(mechanisms),
            "item_count": len(items),
            "goal_count": len(goals),
            "bfs_solved": solved,
            "bfs_shortest_steps": shortest,
            "bfs_states": explored,
        }
    )
    if not solved:
        report.error("bfs.goals", "goals are not reachable from the initial state under the script rules")
    elif isinstance(meta.get("step_count"), int) and meta["step_count"] != shortest:
        report.warning(
            "difficulty.step_count_mismatch",
            f"meta.step_count={meta['step_count']} differs from BFS shortest actions={shortest}",
        )
    return report
