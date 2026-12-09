"""Feedback generation.

Correct answers get a short explanation, wrong answers get coaching that never
reveals the solution. GPT-4 is used when configured; otherwise the template
coach produces a contextual message from the clue anatomy, elapsed time and
hint usage, so behaviour is consistent across providers.
"""

from __future__ import annotations

import hashlib
from typing import Any

from .llm import LLMGateway
from .prompts import FEEDBACK_SYSTEM_PROMPT, build_feedback_prompt
from .utils import truncate

_PRAISE = [
    "漂亮，你抓住了线索之间的关键联系。",
    "推理链完全成立——这正是这道谜题设计的解法。",
    "答对了。你比系统预测的平均玩家更快找到突破口。",
]

_NUDGES_BY_TYPE = {
    "sequence": "建议先把相邻项的差值写成一行，数列的规律往往藏在差里。",
    "cipher": "建议先逆着加密步骤走：最后一步加上去的，最先减掉。",
    "logic_order": "建议从最严格的线索开始，把不可能的排列先划掉。",
    "riddle": "建议把谜面拆成几个意象，逐个对应谜底的真实特征。",
    "wordplay": "建议把字拆开看：偏旁、上下结构、笔画数都可能是线索。",
}


def explain(puzzle: dict[str, Any]) -> str:
    steps = puzzle.get("solution_steps") or []
    if not steps:
        return f"正确答案是「{puzzle.get('answer', '')}」。"
    return "解析：" + " ".join(truncate(str(s), 120) for s in steps)


def praise(puzzle_id: str) -> str:
    index = int(hashlib.sha256(puzzle_id.encode()).hexdigest(), 16) % len(_PRAISE)
    return _PRAISE[index]


def wrong_answer_feedback(
    *,
    puzzle: dict[str, Any],
    player_answer: str,
    time_spent: float,
    hints_used: int,
    llm: LLMGateway | None,
) -> str:
    if llm is not None and llm.available and hints_used < 3:
        result = llm.complete_json(
            system=FEEDBACK_SYSTEM_PROMPT,
            user=build_feedback_prompt(
                title=puzzle.get("title", ""),
                clues=puzzle.get("clues", []),
                player_answer=player_answer,
                time_spent=time_spent,
                hints_used=hints_used,
            ),
            purpose="attempt.feedback",
            temperature=0.7,
            max_tokens=220,
        )
        if result is not None:
            text = str(result.data.get("feedback", "")).strip()
            if text:
                return truncate(text, 160)

    puzzle_type = str(puzzle.get("type", ""))
    nudge = _NUDGES_BY_TYPE.get(
        puzzle_type, "建议回到线索里，逐条写下它排除掉的可能性。"
    )
    if time_spent < 20:
        pacing = "你提交得很快，或许可以先把线索读完再动手。"
    elif time_spent > (puzzle.get("estimated_seconds") or 180) * 2:
        pacing = "你已经花了远超预期的时间，试试从最后一条线索倒推。"
    else:
        pacing = "方向可能只差一步，先验证你已经确定的部分。"
    hint_line = (
        "用一级提示换取一个方向是划算的。" if hints_used == 0 else "提示已用过，试着换一条线索重新组合。"
    )
    return f"{pacing}{nudge}{hint_line}"
