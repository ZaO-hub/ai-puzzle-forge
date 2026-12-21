"""Prompts for M4 fill-slot generation and narrative fragments."""

from __future__ import annotations

import json
from typing import Any

PROMPT_VERSION = "nightgen-v1"


def _facts_block(facts: dict[str, dict[str, Any]], refs: list[str] | None = None) -> str:
    items = []
    for fact_id, fact in facts.items():
        if refs and fact_id not in refs:
            continue
        items.append(f"{fact_id}（解锁日 {fact.get('unlock_day', 1)}）: {fact.get('text', '')}")
    return "\n".join(items)


def build_fills_messages(
    template: dict[str, Any],
    facts: dict[str, dict[str, Any]],
    *,
    avoid_script_ids: list[str] | None = None,
    variant: int = 0,
) -> tuple[str, str]:
    system = (
        "你是《雾港灯塔》夜间解谜的填槽助手。你只输出一个 JSON object，格式严格为 "
        '{"items": {...}, "symbols": {...}, "numbers": {...}, "texts": {...}, "switches": {...}}，'
        "不要输出解释、markdown 或额外字段。"
        "你只能填写模板 variable_slots / item_roles 要求的槽位，不得创造新的 effect、flag、物品 id 或机关答案结构。"
        "中文文本要克制、微悬疑、带一点温情；不写怪物、鬼、血腥、现实品牌或真实人物。"
        "intro 与前两条 hint 不得泄露任何机关答案；提示要逐级递进。"
        "所有文本遵守 max_len；item label 必须从 label_choices 中选择。"
    )
    roles = [
        {
            "slot": f"items.{role['role']}",
            "label_choices": role.get("label_choices") or [],
            "description": role.get("description") or "",
        }
        for role in (template.get("item_roles") or [])
        if isinstance(role, dict)
    ]
    slots = {
        name: descriptor
        for name, descriptor in (template.get("variable_slots") or {}).items()
        if isinstance(descriptor, dict) and descriptor.get("type")
    }
    user = (
        f"模板：{template.get('display_name')}（{template.get('template_id')}）\n"
        f"房间：{template.get('room')}\n"
        f"变体序号：{variant}\n\n"
        f"需要填写的 item 槽位：\n{json.dumps(roles, ensure_ascii=False, indent=2)}\n\n"
        f"需要填写的 variable_slots：\n{json.dumps(slots, ensure_ascii=False, indent=2)}\n\n"
        f"故事事实（只能引用这些，不得矛盾）：\n{_facts_block(facts, template.get('facts_refs'))}\n\n"
        f"避免重复的已有 script_id：{avoid_script_ids or []}\n"
        "请只返回 fills JSON。"
    )
    return system, user


def build_fragment_messages(
    slot: dict[str, Any],
    facts: dict[str, dict[str, Any]],
    *,
    forbidden_terms: list[str] | None = None,
) -> tuple[str, str]:
    system = (
        "你是《雾港灯塔》的叙事碎片写手。只输出 JSON：{\"text\": \"...\"}。"
        "文字克制、微悬疑、带温情；不写怪物、鬼、血腥、现实品牌或真实人物。"
        f"长度必须在 {slot.get('min_len', 30)}–{slot.get('max_len', 120)} 字之间。"
        "必须与给定事实一致，不得提前揭示未解锁事实；禁止出现“老秦还活着”“亲属”“怪物”“鬼”“第二个守夜人组织”。"
    )
    user = (
        f"碎片槽位：{slot.get('slot')}，第 {slot.get('day')} 天，周期 {slot.get('cycle')}\n"
        f"引用事实：{slot.get('facts_refs')}\n"
        f"可用事实：\n{_facts_block(facts, slot.get('facts_refs'))}\n"
        f"禁止出现的词：{forbidden_terms or []}\n"
        "请只返回 {\"text\": \"...\"}。"
    )
    return system, user
