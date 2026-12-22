"""TemplateSpec v1 + fills -> SceneScript v1 composer."""

from __future__ import annotations

import copy
from typing import Any

from .clues import build_mechanism_clue
from .templates import fills_hash, get_fill


def _text(fills: dict[str, Any], ref: Any = None, literal: Any = None, default: str = "") -> str:
    if isinstance(ref, str) and ref:
        value = get_fill(fills, ref)
        return str(value)
    if literal is not None:
        return str(literal)
    return default


def _label(slot: dict[str, Any], template: dict[str, Any], fills: dict[str, Any],
           mechanism_slots: dict[str, dict[str, Any]]) -> str:
    if slot.get("label_ref"):
        return _text(fills, slot.get("label_ref"))
    if slot.get("label") is not None:
        return str(slot.get("label"))
    kind = slot.get("kind")
    if kind == "pickup" and slot.get("item"):
        role = slot["item"]
        try:
            return str(get_fill(fills, f"items.{role}"))
        except KeyError:
            return str(role)
    if kind == "mechanism":
        mech = mechanism_slots.get(slot.get("mechanism"), {})
        if mech.get("label"):
            return str(mech["label"])
        return str(slot.get("mechanism") or slot.get("slot") or "")
    return str(slot.get("slot") or "")


def _rule_effects(rule_spec: dict[str, Any], fills: dict[str, Any]) -> tuple[list[dict[str, Any]], list[str], str]:
    accepts = [str(x) for x in (rule_spec.get("accepts") or [])]
    gives = [str(x) for x in (rule_spec.get("gives") or [])]
    consume_spec = rule_spec.get("consume", None)
    if consume_spec is None:
        consume = accepts
    elif isinstance(consume_spec, bool):
        consume = accepts if consume_spec else []
    elif isinstance(consume_spec, list):
        consume = [str(x) for x in consume_spec]
    else:
        consume = accepts

    effects: list[dict[str, Any]] = []
    for item in consume:
        effects.append({"op": "consume_item", "item": item})
    for item in gives:
        effects.append({"op": "give_item", "item": item})
    flag = rule_spec.get("flag")
    if flag:
        effects.append({"op": "set_flag", "flag": str(flag)})
    goal = rule_spec.get("goal")
    if goal and str(goal) != str(flag or ""):
        effects.append({"op": "set_flag", "flag": str(goal)})
    message = _text(
        fills,
        rule_spec.get("message_ref") or rule_spec.get("success_message_ref"),
        rule_spec.get("message") or rule_spec.get("success_message"),
        "",
    )
    if message:
        effects.append({"op": "message", "text": message})
    return effects, accepts, message


def _build_use_target_rules(slot: dict[str, Any], fills: dict[str, Any]) -> list[dict[str, Any]]:
    rules: list[dict[str, Any]] = []
    specs = slot.get("rules")
    if not isinstance(specs, list) or not specs:
        specs = [slot]
    for spec in specs:
        if not isinstance(spec, dict):
            continue
        if spec is slot:
            requires = list(slot.get("requires") or [])
            forbids = list(slot.get("forbids") or [])
        else:
            requires = list(spec.get("requires") or [])
            forbids = list(spec.get("forbids") or [])
        if spec is slot:
            message = _text(
                fills,
                slot.get("success_message_ref") or slot.get("message_ref"),
                slot.get("success_message") or slot.get("message"),
                "",
            )
            spec_for_effects = dict(slot)
            spec_for_effects["message_ref"] = None
            spec_for_effects["message"] = None
            spec_for_effects["success_message_ref"] = None
            spec_for_effects["success_message"] = None
            effects, accepts, _ = _rule_effects(spec_for_effects, fills)
            if message:
                effects.append({"op": "message", "text": message})
        else:
            effects, accepts, message = _rule_effects(spec, fills)
        rules.append(
            {
                "requires": requires,
                "forbids": forbids,
                "accepts": accepts,
                "effects": effects,
            }
        )
    return rules


def _build_hotspot(slot: dict[str, Any], template: dict[str, Any], fills: dict[str, Any],
                   mechanism_slots: dict[str, dict[str, Any]],
                   mechanism_override: dict[str, Any] | None = None) -> dict[str, Any]:
    kind = slot.get("kind")
    label = _label(slot, template, fills, mechanism_slots)
    if kind == "mechanism" and mechanism_override and mechanism_override.get("title"):
        # A bank puzzle can be installed in any compatible mechanism frame;
        # show the puzzle's own name instead of the frame's old label.
        label = str(mechanism_override["title"])
    hotspot: dict[str, Any] = {
        "id": str(slot["slot"]),
        "label": label,
        "kind": kind,
        "rect": list(slot.get("rect") or []),
    }
    if slot.get("visual"):
        hotspot["visual"] = copy.deepcopy(slot["visual"])
    if kind == "mechanism":
        hotspot["mechanism_id"] = str(slot.get("mechanism") or "")

    requires = [str(x) for x in (slot.get("requires") or [])]
    forbids = [str(x) for x in (slot.get("forbids") or [])]
    if kind == "pickup" and slot.get("flag") and str(slot["flag"]) not in forbids:
        forbids.append(str(slot["flag"]))
    hotspot["requires"] = requires
    hotspot["forbids"] = forbids

    effects: list[dict[str, Any]] = []
    rules: list[dict[str, Any]] = []
    if kind == "pickup":
        item = slot.get("item")
        if item:
            effects.append({"op": "give_item", "item": str(item)})
        if slot.get("flag"):
            effects.append({"op": "set_flag", "flag": str(slot["flag"])})
        if slot.get("clue"):
            effects.append({"op": "add_clue", "clue": str(slot["clue"])})
        message = _text(fills, slot.get("message_ref"), slot.get("message"), "")
        if message:
            effects.append({"op": "message", "text": message})
        hotspot["message"] = message
    elif kind == "use_target":
        rules = _build_use_target_rules(slot, fills)
        hotspot["message"] = _text(fills, slot.get("message_ref"), slot.get("message"), "")
        hotspot["reject_message"] = _text(
            fills,
            slot.get("reject_message_ref") or slot.get("message_ref"),
            slot.get("reject_message") or slot.get("message"),
            hotspot["message"],
        )
    elif kind in {"inspect", "goal"}:
        if slot.get("flag"):
            effects.append({"op": "set_flag", "flag": str(slot["flag"])})
        if slot.get("goal"):
            effects.append({"op": "set_flag", "flag": str(slot["goal"])})
        if slot.get("clue"):
            effects.append({"op": "add_clue", "clue": str(slot["clue"])})
        message = _text(fills, slot.get("message_ref"), slot.get("message"), "")
        if message:
            effects.append({"op": "message", "text": message})
        hotspot["message"] = message

    hotspot["effects"] = effects
    hotspot["rules"] = rules
    return hotspot


def _resolve_params(params: Any, fills: dict[str, Any], template: dict[str, Any]) -> Any:
    if isinstance(params, dict):
        result: dict[str, Any] = {}
        for key, value in params.items():
            if key.endswith("_ref") and isinstance(value, str):
                try:
                    result[key[:-4]] = copy.deepcopy(get_fill(fills, value))
                except KeyError:
                    static = (template.get("variable_slots") or {}).get(value)
                    if isinstance(static, list):
                        result[key[:-4]] = copy.deepcopy(static)
                    else:
                        raise
            else:
                result[key] = _resolve_params(value, fills, template)
        return result
    if isinstance(params, list):
        return [_resolve_params(item, fills, template) for item in params]
    return copy.deepcopy(params)


def _select_layout_bank_entry(
    slot: dict[str, Any],
    fills: dict[str, Any],
    template: dict[str, Any],
    tier: int,
) -> tuple[dict[str, Any], Any, str]:
    """Choose one layout for *tier* from a mechanism's tiered layout bank.

    ``selector_ref`` is a fill slot (usually an integer) so repeated generated
    variants can rotate through the bank without changing the story template.
    """
    bank = slot.get("layout_bank")
    if not isinstance(bank, dict):
        raise ValueError("layout_bank must be an object")
    tiers = bank.get("tiers")
    if not isinstance(tiers, dict) or not tiers:
        raise ValueError("layout_bank.tiers must be a non-empty object")

    tier_key = str(tier)
    group = tiers.get(tier_key)
    if not isinstance(group, list) or not group:
        # Validation requires every supported tier, but keep composing safe if a
        # hand-written template misses one: use the nearest available group.
        parsed: list[tuple[int, str]] = []
        for key in tiers:
            try:
                parsed.append((int(key), str(key)))
            except (TypeError, ValueError):
                continue
        if not parsed:
            raise ValueError(f"layout_bank has no usable tier group for tier {tier}")
        nearest_key = min(parsed, key=lambda item: abs(item[0] - int(tier)))[1]
        group = tiers.get(nearest_key)
    if not isinstance(group, list) or not group:
        raise ValueError(f"layout_bank has no layout for tier {tier}")

    selector_ref = bank.get("selector_ref")
    selector = 0
    if isinstance(selector_ref, str) and selector_ref:
        selector = int(get_fill(fills, selector_ref))
    entry = group[selector % len(group)]
    if not isinstance(entry, dict):
        raise ValueError("layout_bank entry must be an object")
    params = _resolve_params(entry.get("params") or {}, fills, template)
    answer_value = copy.deepcopy(entry.get("answer") or [])
    layout_id = str(entry.get("layout_id") or "")
    return params, answer_value, layout_id


def _build_mechanism(
    slot: dict[str, Any],
    fills: dict[str, Any],
    template: dict[str, Any],
    tier: int,
    override: dict[str, Any] | None = None,
) -> dict[str, Any]:
    mechanism_id = str(slot["slot"])
    mech_type = str(slot.get("type") or "")
    layout_id = ""
    puzzle_id = ""
    if override is not None:
        # A puzzle-bank draw replaces the mechanism's puzzle instance while the
        # template keeps ownership of the reward, hotspot and item chain.
        mech_type = str(override.get("mechanism_type") or mech_type)
        params = copy.deepcopy(override.get("params") or {})
        answer_value = copy.deepcopy(override.get("answer") or [])
        puzzle_id = str(override.get("id") or "")
    elif slot.get("layout_bank") is not None:
        params, answer_value, layout_id = _select_layout_bank_entry(slot, fills, template, tier)
    else:
        params = _resolve_params(slot.get("params") or {}, fills, template)
        if "fixed_answer" in slot:
            answer_value = copy.deepcopy(slot.get("fixed_answer"))
        else:
            answer_value = copy.deepcopy(get_fill(fills, str(slot["answer_ref"])))
    if mech_type == "slider":
        if isinstance(answer_value, list):
            answer = [str(x) for x in answer_value]
        else:
            answer = [str(answer_value)]
    elif isinstance(answer_value, list):
        answer = [str(x) for x in answer_value]
    else:
        answer = [str(answer_value)]
    reward_spec = slot.get("reward") or {}
    reward = {
        "flags": [str(x) for x in (reward_spec.get("flags") or [])],
        "items": [str(x) for x in (reward_spec.get("items") or [])],
        "message": _text(
            fills,
            reward_spec.get("message_ref"),
            reward_spec.get("message"),
            "机关解开了。",
        ),
    }
    type_changed = override is not None and mech_type != str(slot.get("type") or "")
    reject_message = _text(
        fills,
        slot.get("reject_message_ref"),
        slot.get("reject_message"),
        "机关没有反应，答案不对。",
    )
    if type_changed:
        # The template's authored reward/reject prose describes its original
        # mechanism (for example "镜阵把光折回匣中"); when the bank installs a
        # different mechanism type, keep the reward chain but use neutral text.
        title = str(override.get("title") or mechanism_id)
        reward["message"] = f"「{title}」的机关解开了。"
        reject_message = "机关没有反应，答案不对。"
    generated_clue = build_mechanism_clue(mech_type, params, answer)
    if override is not None and isinstance(override.get("clue"), list):
        generated_clue = [str(line) for line in override["clue"] if str(line).strip()]
    if slot.get("show_clue", True) is False:
        generated_clue = []
    result = {
        "id": mechanism_id,
        "type": mech_type,
        "params": params,
        "answer": answer,
        "clue": generated_clue,
        "reward": reward,
        "reject_message": reject_message,
    }
    if layout_id:
        result["layout_id"] = layout_id
    if puzzle_id:
        result["puzzle_id"] = puzzle_id
    return result


def _overlaps(rect: list[float], other: list[float], margin: float = 0.01) -> bool:
    return not (
        rect[0] + rect[2] + margin <= other[0]
        or other[0] + other[2] + margin <= rect[0]
        or rect[1] + rect[3] + margin <= other[1]
        or other[1] + other[3] + margin <= rect[1]
    )


def _place_distractor(existing: list[list[float]], index: int) -> list[float]:
    candidates: list[list[float]] = []
    for row in range(8):
        for col in range(7):
            candidates.append([round(0.015 + col * 0.135, 3), round(0.02 + row * 0.12, 3), 0.10, 0.085])
    ordered = candidates[index % len(candidates):] + candidates[:index % len(candidates)]
    for rect in ordered:
        if not any(_overlaps(rect, other) for other in existing):
            return rect
    return ordered[0]


def _build_clues(
    template: dict[str, Any],
    fills: dict[str, Any],
    mechanisms: list[dict[str, Any]],
) -> list[dict[str, Any]]:
    """Resolve authored clue-card slots.

    A clue slot can copy one derived line from a mechanism (for example the
    legend or the encoded order) so two independent hotspot branches can feed
    one lock without displaying the mechanism's clue inline.
    """
    by_id = {str(m.get("id")): m for m in mechanisms if m.get("id")}
    clues: list[dict[str, Any]] = []
    for index, slot in enumerate(template.get("clue_slots") or []):
        if not isinstance(slot, dict):
            continue
        clue_id = str(slot.get("slot") or slot.get("id") or f"clue_{index + 1}")
        text = ""
        mechanism_ref = slot.get("from_mechanism")
        if mechanism_ref:
            mechanism = by_id.get(str(mechanism_ref))
            if mechanism:
                parts = build_mechanism_clue(
                    str(mechanism.get("type") or ""),
                    mechanism.get("params") or {},
                    [str(x) for x in (mechanism.get("answer") or [])],
                )
                part = int(slot.get("part", 0) or 0)
                if 0 <= part < len(parts):
                    text = parts[part]
        else:
            text = _text(fills, slot.get("text_ref"), slot.get("text"), "")
        if not text:
            continue
        clue = {
            "id": clue_id,
            "title": _text(fills, slot.get("title_ref"), slot.get("title"), ""),
            "text": text,
            "source": _text(fills, slot.get("source_ref"), slot.get("source"), ""),
        }
        if mechanism_ref:
            clue["mechanism_id"] = str(mechanism_ref)
        clues.append(clue)
    return clues


def compose_script(
    template: dict[str, Any],
    fills: dict[str, Any],
    *,
    tier: int,
    cycle: int,
    day: int | None = None,
    source: str = "template",
    model: str | None = None,
    template_dir: str | None = None,
    mechanism_overrides: dict[str, dict[str, Any]] | None = None,
) -> dict[str, Any]:
    """Compose a complete SceneScript v1 from a TemplateSpec and fills."""
    template_id = str(template["template_id"])
    mechanism_slots = {
        str(slot["slot"]): slot
        for slot in (template.get("mechanism_slots") or [])
        if isinstance(slot, dict) and slot.get("slot")
    }
    overrides = mechanism_overrides or {}
    mechanisms = [
        _build_mechanism(slot, fills, template, tier, overrides.get(str(slot.get("slot") or "")))
        for slot in (template.get("mechanism_slots") or [])
        if isinstance(slot, dict)
    ]
    hotspots = [
        _build_hotspot(
            slot,
            template,
            fills,
            mechanism_slots,
            overrides.get(str(slot.get("mechanism") or ""))
            if slot.get("kind") == "mechanism"
            else None,
        )
        for slot in (template.get("hotspot_slots") or [])
        if isinstance(slot, dict)
    ]
    clues = _build_clues(template, fills, mechanisms)

    goals: list[str] = []
    for slot in template.get("hotspot_slots") or []:
        if not isinstance(slot, dict):
            continue
        if slot.get("goal"):
            goals.append(str(slot["goal"]))
        for rule in slot.get("rules") or []:
            if isinstance(rule, dict) and rule.get("goal"):
                goals.append(str(rule["goal"]))
    for goal in template.get("goals") or []:
        goals.append(str(goal))
    # Stable de-duplication preserving first appearance.
    goals = list(dict.fromkeys(goals))

    tier_params = template.get("tier_params") or {}
    params = tier_params.get(str(tier)) or tier_params.get(tier) or {}
    distractors = int(params.get("distractors", 0) or 0)
    pool = [str(x) for x in (template.get("distractor_pool") or []) if str(x).strip()]
    existing_rects = [list(h.get("rect") or []) for h in hotspots]
    for i in range(distractors):
        label = pool[i % len(pool)] if pool else f"杂物 {i + 1}"
        rect = _place_distractor(existing_rects, i)
        existing_rects.append(rect)
        hotspots.append(
            {
                "id": f"distractor_{i + 1}",
                "label": label,
                "kind": "inspect",
                "rect": rect,
                "visual": {"shape": "rect", "color": "#555B63"},
                "requires": [],
                "forbids": [],
                "effects": [{"op": "message", "text": "这里没有特别的线索。"}],
                "rules": [],
                "message": "这里没有特别的线索。",
            }
        )

    items = []
    for role in template.get("item_roles") or []:
        if not isinstance(role, dict):
            continue
        label = str(get_fill(fills, f"items.{role['role']}"))
        choices = role.get("label_choices") or []
        glyph_choices = role.get("glyph_choices") or []
        glyph_index = choices.index(label) if label in choices else 0
        glyph = glyph_choices[glyph_index % len(glyph_choices)] if glyph_choices else str(role.get("glyph") or "?")
        items.append(
            {
                "id": str(role["role"]),
                "label": label,
                "glyph": glyph,
                "description": str(role.get("description") or ""),
            }
        )

    room_spec = template.get("room") or {}
    room = {
        "id": str(room_spec.get("id") or "room"),
        "name": str(room_spec.get("name") or template.get("display_name") or ""),
        "background": str(room_spec.get("background") or "lighthouse_hall"),
        "hotspots": hotspots,
    }

    narrative_slots = template.get("narrative_slots") or {}
    intro = _text(fills, narrative_slots.get("intro"), default="")
    outro = _text(fills, narrative_slots.get("outro"), default="")
    memory = _text(fills, narrative_slots.get("memory"), default="")
    hints = []
    for ref in narrative_slots.get("hints") or []:
        hints.append(_text(fills, ref, default=""))

    digest = fills_hash(fills)
    script_id = f"ns_{template_id}_t{tier}_c{cycle}_{digest[:8]}"
    estimated = int(params.get("estimated_seconds") or template.get("estimated_seconds") or 300)
    cycle_value = int(cycle)
    day_value = int(day) if day is not None else (cycle_value - 1) * 5 + 1

    return {
        "schema_version": 1,
        "script_id": script_id,
        "template_id": template_id,
        "title": str(template.get("title") or template.get("display_name") or template_id),
        "cycle": cycle_value,
        "day": day_value,
        "tier": int(tier),
        "theme": str(template.get("theme") or "mist-harbor"),
        "estimated_seconds": estimated,
        "rooms": [room],
        "items": items,
        "mechanisms": mechanisms,
        "clues": clues,
        "goals": goals,
        "narrative": {
            "intro": intro,
            "outro": outro,
            "memory": memory,
            "hints": hints,
        },
        "meta": {
            "step_count": len(template.get("solution_skeleton") or []),
            "room_count": 1,
            "hotspot_count": len(hotspots),
            "distractor_count": distractors,
            "source": source,
            "model": model,
        },
    }
