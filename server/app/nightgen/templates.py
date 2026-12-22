"""TemplateSpec v1 loading, structural validation and deterministic fills."""

from __future__ import annotations

import copy
import hashlib
import json
from pathlib import Path
from typing import Any

from ..config import REPO_ROOT
from . import mirror

DEFAULT_CONTENT_DIR = REPO_ROOT / "content"
TEMPLATE_FIELDS = (
    "schema_version",
    "template_id",
    "display_name",
    "room",
    "tier_range",
    "cycle_range",
    "item_roles",
    "variable_slots",
    "hotspot_slots",
    "mechanism_slots",
    "item_graph",
    "solution_skeleton",
    "narrative_slots",
    "distractor_pool",
    "tier_params",
)
VALID_BACKGROUNDS = {
    "lighthouse_hall",
    "tool_room",
    "tide_room",
    "stairwell",
    "power_room",
    "signal_room",
}
VALID_KINDS = {"pickup", "use_target", "mechanism", "inspect", "goal"}
VALID_MECHANISM_TYPES = {"symbol_lock", "switch_sequence", "slider", "mirror_light"}
FILL_GROUPS = ("items", "symbols", "numbers", "texts", "switches")


def load_template(path: str | Path) -> dict[str, Any]:
    data = json.loads(Path(path).read_text(encoding="utf-8"))
    if not isinstance(data, dict):
        raise ValueError(f"template file must contain a JSON object: {path}")
    return data


def load_templates(directory: str | Path | None = None) -> dict[str, dict[str, Any]]:
    root = Path(directory) if directory else DEFAULT_CONTENT_DIR / "templates"
    templates: dict[str, dict[str, Any]] = {}
    for path in sorted(root.glob("*.json")):
        template = load_template(path)
        template_id = str(template.get("template_id") or path.stem)
        templates[template_id] = template
    return templates


def load_content_json(name: str, directory: str | Path | None = None) -> Any:
    root = Path(directory) if directory else DEFAULT_CONTENT_DIR
    return json.loads((root / name).read_text(encoding="utf-8"))


def load_facts(directory: str | Path | None = None) -> dict[str, dict[str, Any]]:
    payload = load_content_json("facts.json", directory)
    facts = payload.get("facts", payload) if isinstance(payload, dict) else payload
    return {str(item["id"]): item for item in facts if isinstance(item, dict) and item.get("id")}


def load_endings_content(directory: str | Path | None = None) -> dict[str, dict[str, Any]]:
    payload = load_content_json("endings.json", directory)
    endings = payload.get("endings", payload) if isinstance(payload, dict) else payload
    return {str(item["ending_id"]): item for item in endings if isinstance(item, dict)}


# ------------------------------------------------------------------ structural
def _fill_paths(template: dict[str, Any]) -> list[str]:
    paths: list[str] = []
    for role in template.get("item_roles") or []:
        if isinstance(role, dict) and role.get("role"):
            paths.append(f"items.{role['role']}")
    for name, descriptor in (template.get("variable_slots") or {}).items():
        if isinstance(descriptor, dict) and descriptor.get("type"):
            paths.append(name)
    return paths


def _domain(template: dict[str, Any], descriptor: dict[str, Any]) -> list[Any]:
    if "domain" in descriptor:
        return list(descriptor.get("domain") or [])
    subset = descriptor.get("subset_of")
    if subset:
        source = (template.get("variable_slots") or {}).get(subset)
        if isinstance(source, list):
            return list(source)
    return []


def validate_template(template: dict[str, Any]) -> list[str]:
    errors: list[str] = []
    if not isinstance(template, dict):
        return ["template must be a JSON object"]
    for field in TEMPLATE_FIELDS:
        if field not in template:
            errors.append(f"missing top-level field: {field}")
    if template.get("schema_version") != 1:
        errors.append("schema_version must be 1")
    if not str(template.get("template_id") or "").strip():
        errors.append("template_id is required")
    if not str(template.get("display_name") or "").strip():
        errors.append("display_name is required")

    room = template.get("room")
    if not isinstance(room, dict):
        errors.append("room must be an object")
    else:
        if not room.get("id") or not room.get("name"):
            errors.append("room.id and room.name are required")
        if room.get("background") not in VALID_BACKGROUNDS:
            errors.append(f"room.background must be one of {sorted(VALID_BACKGROUNDS)}")

    for key in ("tier_range", "cycle_range"):
        value = template.get(key)
        if not (isinstance(value, list) and len(value) == 2 and all(isinstance(v, int) for v in value)):
            errors.append(f"{key} must be [min, max] integers")
        elif value[0] > value[1] or value[0] < 1 or value[1] > (6 if key == "tier_range" else 4):
            errors.append(f"{key} is out of range")

    roles: dict[str, dict[str, Any]] = {}
    for index, role in enumerate(template.get("item_roles") or []):
        if not isinstance(role, dict):
            errors.append(f"item_roles[{index}] must be an object")
            continue
        role_id = role.get("role")
        if not role_id:
            errors.append(f"item_roles[{index}].role is required")
            continue
        if role_id in roles:
            errors.append(f"duplicate item role: {role_id}")
        roles[role_id] = role
        choices = role.get("label_choices")
        if not (isinstance(choices, list) and choices and all(isinstance(c, str) and c for c in choices)):
            errors.append(f"item_roles[{role_id}].label_choices must be a non-empty string list")

    slots = template.get("variable_slots")
    if not isinstance(slots, dict):
        errors.append("variable_slots must be an object")
        slots = {}
    for name, descriptor in slots.items():
        if isinstance(descriptor, list):
            if not descriptor:
                errors.append(f"variable_slots[{name}] domain must not be empty")
            continue
        if not isinstance(descriptor, dict):
            errors.append(f"variable_slots[{name}] must be an array or object")
            continue
        kind = descriptor.get("type")
        if kind not in {"text", "sequence", "integer", "enum"}:
            errors.append(f"variable_slots[{name}].type must be text/sequence/integer/enum")
            continue
        if kind == "text":
            if not isinstance(descriptor.get("max_len"), int) or descriptor["max_len"] <= 0:
                errors.append(f"variable_slots[{name}].max_len must be positive")
            if not descriptor.get("default") and not descriptor.get("choices"):
                errors.append(f"variable_slots[{name}] text needs default or choices")
        elif kind == "integer":
            lo, hi = descriptor.get("min"), descriptor.get("max")
            if not (isinstance(lo, int) and isinstance(hi, int) and lo <= hi):
                errors.append(f"variable_slots[{name}] needs integer min <= max")
        elif kind == "enum":
            if not descriptor.get("choices"):
                errors.append(f"variable_slots[{name}] enum needs choices")
        elif kind == "sequence":
            length = descriptor.get("length")
            domain = _domain(template, descriptor)
            if not isinstance(length, int) or length <= 0:
                errors.append(f"variable_slots[{name}].length must be positive")
            if not domain:
                errors.append(f"variable_slots[{name}] needs a non-empty domain/subset_of")
            elif isinstance(length, int) and descriptor.get("unique", True) and len(domain) < length:
                errors.append(f"variable_slots[{name}] domain is smaller than unique length")
            if not isinstance(descriptor.get("unique", True), bool):
                errors.append(f"variable_slots[{name}].unique must be bool")

    mechanism_ids: set[str] = set()
    mechanism_types: dict[str, str] = {}
    for index, slot in enumerate(template.get("mechanism_slots") or []):
        if not isinstance(slot, dict):
            errors.append(f"mechanism_slots[{index}] must be an object")
            continue
        slot_id = slot.get("slot")
        if not slot_id:
            errors.append(f"mechanism_slots[{index}].slot is required")
            continue
        if slot_id in mechanism_ids:
            errors.append(f"duplicate mechanism slot: {slot_id}")
        mechanism_ids.add(slot_id)
        mechanism_types[str(slot_id)] = str(slot.get("type") or "")
        if slot.get("type") not in VALID_MECHANISM_TYPES:
            errors.append(f"mechanism_slots[{slot_id}].type is unsupported")
        if "show_clue" in slot and not isinstance(slot.get("show_clue"), bool):
            errors.append(f"mechanism_slots[{slot_id}].show_clue must be bool")
        answer_ref = slot.get("answer_ref")
        fixed_answer = slot.get("fixed_answer")
        layout_bank = slot.get("layout_bank")
        if layout_bank is not None:
            if slot.get("type") != "mirror_light":
                errors.append(f"mechanism_slots[{slot_id}].layout_bank is only supported for mirror_light")
            if answer_ref or fixed_answer is not None:
                errors.append(
                    f"mechanism_slots[{slot_id}] must not mix layout_bank with answer_ref/fixed_answer"
                )
            if not isinstance(layout_bank, dict):
                errors.append(f"mechanism_slots[{slot_id}].layout_bank must be an object")
                layout_bank = {}
            selector_ref = layout_bank.get("selector_ref")
            if not selector_ref or selector_ref not in _fill_paths(template):
                errors.append(
                    f"mechanism_slots[{slot_id}].layout_bank.selector_ref is missing or unknown: {selector_ref}"
                )
            tiers = layout_bank.get("tiers")
            if not isinstance(tiers, dict) or not tiers:
                errors.append(f"mechanism_slots[{slot_id}].layout_bank.tiers must be a non-empty object")
                tiers = {}
            for tier_key, group in tiers.items():
                try:
                    tier_number = int(tier_key)
                except (TypeError, ValueError):
                    errors.append(f"mechanism_slots[{slot_id}].layout_bank tier key must be an integer")
                    continue
                if not isinstance(group, list) or not group:
                    errors.append(
                        f"mechanism_slots[{slot_id}].layout_bank tier {tier_key} must be a non-empty list"
                    )
                    continue
                for entry_index, entry in enumerate(group):
                    if not isinstance(entry, dict):
                        errors.append(
                            f"mechanism_slots[{slot_id}].layout_bank[{tier_key}][{entry_index}] must be an object"
                        )
                        continue
                    params = entry.get("params")
                    answer = entry.get("answer")
                    if not isinstance(params, dict) or not isinstance(answer, list) or not answer:
                        errors.append(
                            f"mechanism_slots[{slot_id}].layout_bank[{tier_key}][{entry_index}] needs params and answer"
                        )
                        continue
                    for message in mirror.validate_params(params, answer):
                        errors.append(
                            f"mechanism_slots[{slot_id}].layout_bank[{tier_key}][{entry_index}]: {message}"
                        )
                    layout_id = entry.get("layout_id")
                    if not str(layout_id or "").strip():
                        errors.append(
                            f"mechanism_slots[{slot_id}].layout_bank[{tier_key}][{entry_index}] needs layout_id"
                        )
            # A tiered mirror mechanism must provide at least one layout for every
            # tier this template can be generated at.
            tier_range = template.get("tier_range")
            if isinstance(tier_range, list) and len(tier_range) == 2:
                for required_tier in range(int(tier_range[0]), int(tier_range[1]) + 1):
                    if str(required_tier) not in tiers:
                        errors.append(
                            f"mechanism_slots[{slot_id}].layout_bank is missing tier {required_tier}"
                        )
        else:
            if answer_ref and fixed_answer is not None:
                errors.append(
                    f"mechanism_slots[{slot_id}] must use either answer_ref or fixed_answer, not both"
                )
            if fixed_answer is None:
                if not answer_ref or answer_ref not in _fill_paths(template):
                    errors.append(f"mechanism_slots[{slot_id}].answer_ref is missing or unknown: {answer_ref}")
            elif not isinstance(fixed_answer, list) or not fixed_answer:
                errors.append(f"mechanism_slots[{slot_id}].fixed_answer must be a non-empty list")
        reward = slot.get("reward") or {}
        for item in reward.get("items") or []:
            if item not in roles:
                errors.append(f"mechanism_slots[{slot_id}].reward.items references unknown role: {item}")

    clue_ids: set[str] = set()
    for index, slot in enumerate(template.get("clue_slots") or []):
        if not isinstance(slot, dict):
            errors.append(f"clue_slots[{index}] must be an object")
            continue
        clue_id = slot.get("slot") or slot.get("id")
        if not clue_id:
            errors.append(f"clue_slots[{index}].slot is required")
            continue
        clue_id = str(clue_id)
        if clue_id in clue_ids:
            errors.append(f"duplicate clue slot: {clue_id}")
        clue_ids.add(clue_id)
        mechanism_ref = slot.get("from_mechanism")
        if mechanism_ref:
            if mechanism_ref not in mechanism_ids:
                errors.append(f"clue_slots[{clue_id}].from_mechanism is unknown: {mechanism_ref}")
            elif mechanism_types.get(str(mechanism_ref)) == "mirror_light":
                errors.append(f"clue_slots[{clue_id}] cannot derive text from mirror_light")
            else:
                part = slot.get("part", 0)
                if not isinstance(part, int) or part < 0:
                    errors.append(f"clue_slots[{clue_id}].part must be a non-negative integer")
                elif mechanism_types.get(str(mechanism_ref)) == "slider" and part != 0:
                    errors.append(f"clue_slots[{clue_id}] slider only has part 0")
                elif part > 1:
                    errors.append(f"clue_slots[{clue_id}].part must be 0 or 1")
        for key in ("title_ref", "source_ref", "text_ref"):
            ref = slot.get(key)
            if ref and ref not in _fill_paths(template):
                errors.append(f"clue_slots[{clue_id}].{key} is unknown: {ref}")

    hotspot_ids: set[str] = set()
    attached_clue_ids: set[str] = set()
    goals: list[str] = []
    for index, slot in enumerate(template.get("hotspot_slots") or []):
        if not isinstance(slot, dict):
            errors.append(f"hotspot_slots[{index}] must be an object")
            continue
        slot_id = slot.get("slot")
        if not slot_id:
            errors.append(f"hotspot_slots[{index}].slot is required")
            continue
        if slot_id in hotspot_ids:
            errors.append(f"duplicate hotspot slot: {slot_id}")
        hotspot_ids.add(slot_id)
        kind = slot.get("kind")
        if kind not in VALID_KINDS:
            errors.append(f"hotspot_slots[{slot_id}].kind is invalid: {kind}")
        rect = slot.get("rect")
        if not (isinstance(rect, list) and len(rect) == 4 and all(isinstance(v, (int, float)) for v in rect)):
            errors.append(f"hotspot_slots[{slot_id}].rect must be [x,y,w,h]")
        elif rect[2] <= 0 or rect[3] <= 0 or rect[0] < 0 or rect[1] < 0 or rect[0] + rect[2] > 1 or rect[1] + rect[3] > 1:
            errors.append(f"hotspot_slots[{slot_id}].rect is outside 0..1")
        if kind == "pickup" and slot.get("item") not in roles:
            errors.append(f"hotspot_slots[{slot_id}] pickup item is unknown")
        if kind == "mechanism" and slot.get("mechanism") not in mechanism_ids:
            errors.append(f"hotspot_slots[{slot_id}] mechanism is unknown")
        clue_ref = slot.get("clue")
        if clue_ref:
            if clue_ref not in clue_ids:
                errors.append(f"hotspot_slots[{slot_id}].clue references unknown clue: {clue_ref}")
            elif kind not in {"pickup", "inspect", "goal"}:
                errors.append(f"hotspot_slots[{slot_id}].clue is only supported for pickup/inspect/goal")
            else:
                attached_clue_ids.add(str(clue_ref))
        for key in ("accepts", "gives", "consume"):
            value = slot.get(key)
            if isinstance(value, list):
                for item in value:
                    if item not in roles:
                        errors.append(f"hotspot_slots[{slot_id}].{key} references unknown role: {item}")
            elif value is not None and key != "consume":
                errors.append(f"hotspot_slots[{slot_id}].{key} must be a list")
        for rule in slot.get("rules") or []:
            if not isinstance(rule, dict):
                errors.append(f"hotspot_slots[{slot_id}].rules entries must be objects")
                continue
            for key in ("accepts", "gives", "consume"):
                value = rule.get(key)
                if isinstance(value, list):
                    for item in value:
                        if item not in roles:
                            errors.append(f"hotspot_slots[{slot_id}].rules.{key} unknown role: {item}")
            if rule.get("goal"):
                goals.append(str(rule["goal"]))
        if slot.get("goal"):
            goals.append(str(slot["goal"]))

    for clue_id in sorted(clue_ids - attached_clue_ids):
        errors.append(f"clue slot {clue_id} is never attached to a hotspot")

    if not goals:
        errors.append("template must define at least one goal (hotspot/rules goal)")
    if not isinstance(template.get("solution_skeleton"), list) or not template.get("solution_skeleton"):
        errors.append("solution_skeleton must be a non-empty list")
    if not isinstance(template.get("narrative_slots"), dict):
        errors.append("narrative_slots must be an object")
    if not isinstance(template.get("tier_params"), dict) or not template.get("tier_params"):
        errors.append("tier_params must be an object")
    if not isinstance(template.get("distractor_pool"), list):
        errors.append("distractor_pool must be a list")

    for ref in template.get("facts_refs") or []:
        if not (isinstance(ref, str) and ref.startswith("F") and ref[1:].isdigit()):
            errors.append(f"facts_refs contains invalid fact id: {ref}")
    return errors


# -------------------------------------------------------------------- fills
def get_fill(fills: dict[str, Any], path: str) -> Any:
    current: Any = fills
    for part in str(path).split("."):
        if not isinstance(current, dict) or part not in current:
            raise KeyError(f"fill slot missing: {path}")
        current = current[part]
    return current


def set_fill(fills: dict[str, Any], path: str, value: Any) -> None:
    parts = str(path).split(".")
    current = fills
    for part in parts[:-1]:
        if not isinstance(current.get(part), dict):
            current[part] = {}
        current = current[part]
    current[parts[-1]] = value


def default_fills(template: dict[str, Any], variant: int = 0) -> dict[str, Any]:
    """Deterministic offline fills; `variant` rotates choices to make variants."""
    fills: dict[str, Any] = {}
    for index, role in enumerate(template.get("item_roles") or []):
        if not isinstance(role, dict):
            continue
        choices = role.get("label_choices") or []
        if not choices:
            raise ValueError(f"item role {role.get('role')} has no label_choices")
        set_fill(fills, f"items.{role['role']}", choices[(variant + index) % len(choices)])

    for name, descriptor in (template.get("variable_slots") or {}).items():
        if not isinstance(descriptor, dict) or not descriptor.get("type"):
            continue
        kind = descriptor["type"]
        if kind == "text":
            choices = descriptor.get("choices")
            if isinstance(choices, list) and choices:
                value = choices[variant % len(choices)]
            else:
                value = descriptor.get("default")
            if not isinstance(value, str):
                raise ValueError(f"text slot {name} has no default/choices")
        elif kind == "enum":
            choices = descriptor.get("choices") or []
            value = choices[variant % len(choices)]
        elif kind == "integer":
            lo = int(descriptor["min"])
            hi = int(descriptor["max"])
            value = lo + (variant % (hi - lo + 1))
        elif kind == "sequence":
            domain = _domain(template, descriptor)
            length = int(descriptor["length"])
            unique = bool(descriptor.get("unique", True))
            if not domain:
                raise ValueError(f"sequence slot {name} has no domain")
            if unique and len(domain) < length:
                raise ValueError(f"sequence slot {name} domain smaller than length")
            start = variant % len(domain)
            if unique:
                value = [domain[(start + i) % len(domain)] for i in range(length)]
            else:
                value = [domain[(start + i) % len(domain)] for i in range(length)]
        else:
            raise ValueError(f"unsupported variable slot type {kind} at {name}")
        set_fill(fills, name, copy.deepcopy(value))
    return fills


def fills_hash(fills: dict[str, Any]) -> str:
    canonical = json.dumps(fills, ensure_ascii=False, sort_keys=True, separators=(",", ":"))
    return hashlib.sha256(canonical.encode("utf-8")).hexdigest()
