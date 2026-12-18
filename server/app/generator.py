"""Puzzle generation.

Two production paths:

* ``llm``     - GPT-4 with the versioned prompt in ``prompts.py``, validated by
  Pydantic. Any failure (network, quota, bad JSON, spoiler leak, duplicate
  title) degrades to the offline forge instead of surfacing an error to the
  player.
* ``offline`` - deterministic, template-driven forge. It is not a stub: it
  produces solvable puzzles with real answers, graded hints and explanations,
  which keeps the game playable during LLM incidents and makes the whole
  system testable without network access.
"""

from __future__ import annotations

import logging
import random
from dataclasses import dataclass, field
from itertools import permutations
from typing import Any

from pydantic import BaseModel, Field, ValidationError, field_validator

from .config import Settings
from .difficulty import difficulty_to_rating, estimate_seconds
from .llm import LLMGateway
from .prompts import PROMPT_VERSION, SYSTEM_PROMPT, build_generation_prompt
from .schemas import PuzzleGenerateRequest, PuzzleType
from .storage import Store
from .utils import new_id, normalize_answer, truncate, utcnow

log = logging.getLogger("puzzleforge.generator")

HINT_PENALTIES = (0.20, 0.15, 0.10)  # incremental cost of hint levels 1..3

THEMES: dict[str, dict[str, list[str]]] = {
    "失落文明": {
        "roles": ["考古学家", "遗迹测绘师", "文物修复师"],
        "places": ["沉入沙海的太阳神殿", "被藤蔓吞没的观星台", "地下的青铜回廊"],
        "props": ["刻满符号的石板", "生锈的星盘", "半截青铜钥匙"],
        "mood": ["空气里有干燥的尘土味", "远处的机关仍在缓慢运转", "壁画上的颜料尚未褪尽"],
    },
    "深海遗迹": {
        "roles": ["深潜员", "海洋考古队员", "潜航器驾驶员"],
        "places": ["海沟底部的穹顶城", "发着蓝光的珊瑚塔", "沉船断裂的货舱"],
        "props": ["压力舱里的铜盘", "附着的藤壶铭牌", "半透明的鲸骨罗盘"],
        "mood": ["探照灯只能照亮三米", "水压让舱壁发出低鸣", "气泡贴着面罩向上逃逸"],
    },
    "蒸汽朋克": {
        "roles": ["齿轮技师", "飞艇领航员", "地下工厂的学徒"],
        "places": ["永不停机的钟楼", "云雾中的飞艇码头", "锅炉轰鸣的铸造车间"],
        "props": ["黄铜差分机", "刻度的压力表", "缠着皮带的发条盒"],
        "mood": ["蒸汽从脚边喷出", "压力表的指针在红区边缘颤抖", "煤灰落在睫毛上"],
    },
    "星际拓荒": {
        "roles": ["殖民地工程师", "轨道站值班员", "深空信标维护员"],
        "places": ["停止自转的前哨站", "环形山下的冰层矿井", "废弃的跃迁中继站"],
        "props": ["离线的主控终端", "结霜的数据核心", "只剩一格电的示波器"],
        "mood": ["舷窗外是永恒的黑", "循环风扇发出规律的咔嗒声", "氧气余量只剩四个小时"],
    },
    "古墓探险": {
        "roles": ["探险家", "墓室机关研究者", "寻宝人"],
        "places": ["悬棺之上的耳室", "长明灯照亮的甬道", "刻着壁画的墓道尽头"],
        "props": ["九宫格铜锁", "缠着丝线的木匣", "写满小篆的绢帛"],
        "mood": ["火把的影子在墙上摇晃", "脚下传来空洞的回声", "潮湿的土腥味越来越重"],
    },
    "赛博都市": {
        "roles": ["数据侦探", "义体维修师", "街区网络管理员"],
        "places": ["霓虹雨夜的旧城区", "废弃的数据中心", "高架桥下的地下诊所"],
        "props": ["加密的存储芯片", "被烧毁的终端", "一枚二手义体接口"],
        "mood": ["雨滴在霓虹灯里变成彩色", "远处传来警笛", "电流声像蚊虫一样环绕"],
    },
}
THEME_NAMES = list(THEMES)
LOCALES = ["zh-CN", "zh-TW", "en-US"]
DEFAULT_THEME = "失落文明"


class GeneratedPuzzle(BaseModel):
    """Schema the LLM (or forge) must satisfy before persistence."""

    title: str = Field(min_length=2, max_length=40)
    narrative: str = Field(min_length=20, max_length=800)
    type: PuzzleType
    difficulty: int = Field(ge=1, le=100)
    diagram: str = Field(default="", max_length=1500)
    clues: list[str] = Field(min_length=2, max_length=8)
    answer: str = Field(min_length=1, max_length=40)
    answer_aliases: list[str] = Field(default_factory=list, max_length=6)
    solution_steps: list[str] = Field(min_length=1, max_length=12)
    hints: list[dict[str, Any]] = Field(min_length=3, max_length=3)
    tags: list[str] = Field(default_factory=list, max_length=8)
    estimated_seconds: int = Field(default=180, ge=30, le=1800)

    @field_validator("clues", "solution_steps", "tags")
    @classmethod
    def _clean_list(cls, values: list[str]) -> list[str]:
        cleaned = [v.strip() for v in values if str(v).strip()]
        if not cleaned:
            raise ValueError("list must contain at least one non-empty item")
        return cleaned


@dataclass
class GenerateOutcome:
    doc: dict[str, Any]
    source: str
    fallback_reason: str | None = None
    warnings: list[str] = field(default_factory=list)


class PuzzleGenerator:
    COLLECTION = "puzzles"

    def __init__(
        self,
        settings: Settings,
        store: Store,
        llm: LLMGateway,
        rng: random.Random | None = None,
    ) -> None:
        self._settings = settings
        self._store = store
        self._llm = llm
        self._rng = rng or random.Random()

    # ------------------------------------------------------------------ public
    def generate(self, req: PuzzleGenerateRequest) -> GenerateOutcome:
        theme = req.theme if req.theme in THEMES else DEFAULT_THEME
        puzzle_type = req.puzzle_type.value if req.puzzle_type else None
        target_seconds = estimate_seconds(req.difficulty)

        if self._llm.available:
            doc = self._generate_with_llm(req, theme, puzzle_type, target_seconds)
            if doc is not None:
                return GenerateOutcome(doc=doc, source="llm")

        doc = self._forge(
            theme=theme,
            puzzle_type=puzzle_type,
            difficulty=req.difficulty,
            locale=req.locale,
            tags=req.tags,
            target_seconds=target_seconds,
        )
        reason = None if not self._llm.available else "llm_unavailable_or_invalid"
        return GenerateOutcome(doc=doc, source="offline", fallback_reason=reason)

    def generate_batch(self, req: PuzzleGenerateRequest, count: int) -> list[dict[str, Any]]:
        docs: list[dict[str, Any]] = []
        avoid = list(req.avoid_titles)
        for _ in range(max(0, count)):
            sub = req.model_copy(update={"avoid_titles": avoid[-20:]})
            outcome = self.generate(sub)
            docs.append(outcome.doc)
            avoid.append(outcome.doc["title"])
        return docs

    # ------------------------------------------------------------------- LLM
    def _generate_with_llm(
        self, req: PuzzleGenerateRequest, theme: str, puzzle_type: str | None, target_seconds: int
    ) -> dict[str, Any] | None:
        prompt = build_generation_prompt(
            theme=theme,
            puzzle_type=puzzle_type,
            difficulty=req.difficulty,
            locale=req.locale,
            tags=req.tags,
            avoid_titles=req.avoid_titles,
            target_seconds=target_seconds,
        )
        result = self._llm.complete_json(
            system=SYSTEM_PROMPT,
            user=prompt,
            purpose="puzzle.generate",
            temperature=0.9,
            max_tokens=3000,
        )
        if result is None:
            return None
        try:
            generated = GeneratedPuzzle.model_validate(result.data)
        except ValidationError as exc:
            log.warning("LLM puzzle failed schema validation: %s", exc.errors()[:3])
            return None
        if puzzle_type and generated.type.value != puzzle_type:
            log.info("LLM changed puzzle type %s -> %s, accepting", puzzle_type, generated.type.value)
        if not self._spoiler_free(generated):
            log.warning("LLM puzzle rejected: answer leaked in narrative/hints")
            return None
        if self._title_exists(generated.title):
            log.info("LLM puzzle rejected: duplicate title %s", generated.title)
            return None
        return self._to_doc(generated, locale=req.locale, source="llm", model=result.model, theme=theme)

    def _spoiler_free(self, puzzle: GeneratedPuzzle) -> bool:
        answer = normalize_answer(puzzle.answer)
        if len(answer) < 2:
            return True  # single character answers appear inside ordinary words
        haystacks = [puzzle.narrative, puzzle.diagram] + [
            h.get("text", "") for h in puzzle.hints if int(h.get("level", 1)) < 3
        ]
        return all(answer not in normalize_answer(text) for text in haystacks)

    def _title_exists(self, title: str) -> bool:
        return bool(self._store.find(self.COLLECTION, {"title": title.strip()}, limit=1))

    # ----------------------------------------------------------------- forge
    def _forge(
        self,
        *,
        theme: str,
        puzzle_type: str | None,
        difficulty: int,
        locale: str,
        tags: list[str],
        target_seconds: int,
    ) -> dict[str, Any]:
        rng = self._rng
        ctx = THEMES.get(theme, THEMES[DEFAULT_THEME])
        chosen = puzzle_type or rng.choice(
            ["pattern", "observation", "combination", "cipher", "riddle", "wordplay", "logic_order"]
        )
        builders = {
            "sequence": self._forge_sequence,
            "cipher": self._forge_cipher,
            "logic_order": self._forge_logic_order,
            "riddle": lambda **kw: self._forge_riddle(kind="riddle", **kw),
            "wordplay": lambda **kw: self._forge_riddle(kind="wordplay", **kw),
            "pattern": self._forge_pattern,
            "observation": self._forge_observation,
            "combination": self._forge_combination,
        }
        payload = builders[chosen](  # type: ignore[operator]
            theme=theme, ctx=ctx, difficulty=difficulty
        )
        payload["type"] = chosen
        payload["difficulty"] = difficulty
        payload["tags"] = list(dict.fromkeys(payload.get("tags", []) + tags + [theme]))[:6]
        payload["estimated_seconds"] = target_seconds
        payload["narrative"] = self._narrative(ctx, theme, payload["title"], payload.get("objective", ""))
        generated = GeneratedPuzzle.model_validate(payload)
        return self._to_doc(generated, locale=locale, source="offline", model=None, theme=theme)

    def _narrative(self, ctx: dict[str, list[str]], theme: str, title: str, objective: str) -> str:
        rng = self._rng
        role = rng.choice(ctx["roles"])
        place = rng.choice(ctx["places"])
        prop = rng.choice(ctx["props"])
        mood = rng.choice(ctx["mood"])
        return (
            f"你是{role}，此刻正身处{place}。{mood}，而你手里只剩下{prop}。"
            f"{objective}门在你身后合拢，空气停止了流动——你只有一次机会。"
        )

    # ------------------------------------------------------------ sequence
    def _forge_sequence(self, *, theme: str, ctx: dict[str, list[str]], difficulty: int) -> dict[str, Any]:
        rng = self._rng
        if difficulty <= 35:
            kind = rng.choice(["arith", "geom", "alt"])
        elif difficulty <= 70:
            kind = rng.choice(["quad", "fib", "second_diff"])
        else:
            kind = rng.choice(["interleave", "digitsum"])

        explanation: list[str] = []
        if kind == "arith":
            start, step = rng.randint(2, 12), rng.randint(3, 9)
            terms = [start + step * i for i in range(5)]
            answer = start + step * 5
            explanation = [f"相邻两项之差恒为 {step}", f"第 6 项 = 第 5 项 + {step}"]
            rule_desc = f"每一项都比前一项大 {step}"
        elif kind == "geom":
            start, ratio = rng.randint(1, 4), rng.choice([2, 3])
            terms = [start * ratio**i for i in range(5)]
            answer = start * ratio**5
            explanation = [f"相邻两项之比恒为 {ratio}", f"第 6 项 = 第 5 项 × {ratio}"]
            rule_desc = f"每一项都是前一项的 {ratio} 倍"
        elif kind == "alt":
            start, plus, minus = rng.randint(3, 10), rng.randint(4, 9), rng.randint(1, 5)
            terms = [start]
            for i in range(4):
                terms.append(terms[-1] + (plus if i % 2 == 0 else -minus))
            answer = terms[-1] + (plus if 4 % 2 == 0 else -minus)
            explanation = [f"奇数步加 {plus}，偶数步减 {minus}", "第 6 项延续第 5 步的加法"]
            rule_desc = f"交替加 {plus}、减 {minus}"
        elif kind == "quad":
            offset, base = rng.randint(1, 6), rng.randint(1, 5)
            terms = [(base + i) ** 2 + offset for i in range(5)]
            answer = (base + 5) ** 2 + offset
            explanation = ["观察相邻差：差值本身构成等差数列", f"通项为 n² + {offset}（n 从 {base} 开始）"]
            rule_desc = f"通项是 n² + {offset}"
        elif kind == "fib":
            a, b = rng.randint(1, 4), rng.randint(2, 6)
            terms = [a, b]
            while len(terms) < 5:
                terms.append(terms[-1] + terms[-2])
            answer = terms[-1] + terms[-2]
            explanation = ["从第三项起，每项等于前两项之和"]
            rule_desc = "每项等于前两项之和"
        elif kind == "second_diff":
            start, first_diff, inc = rng.randint(1, 8), rng.randint(2, 6), rng.randint(2, 5)
            terms = [start]
            diff = first_diff
            for _ in range(4):
                terms.append(terms[-1] + diff)
                diff += inc
            answer = terms[-1] + diff
            explanation = [f"一阶差分为 {first_diff}、{first_diff + inc}、{first_diff + 2 * inc}…", f"差分每次递增 {inc}"]
            rule_desc = f"差分成等差数列，公差 {inc}"
        elif kind == "interleave":
            a, da = rng.randint(1, 6), rng.randint(2, 5)
            b, db = rng.randint(2, 9), rng.randint(3, 7)
            odd = [a + da * i for i in range(3)]
            even = [b + db * i for i in range(3)]
            terms = [odd[0], even[0], odd[1], even[1], odd[2], even[2]]
            answer = even[2] + db
            explanation = [f"奇数位是公差 {da} 的等差数列", f"偶数位是公差 {db} 的等差数列，第 7 项属于偶数位序列"]
            rule_desc = "两个等差数列交错排列"
        else:  # digitsum
            current = rng.randint(12, 30)
            terms = [current]
            for _ in range(4):
                current += sum(int(ch) for ch in str(current))
                terms.append(current)
            answer = terms[-1] + sum(int(ch) for ch in str(terms[-1]))
            explanation = ["每项的增量等于该项各位数字之和"]
            rule_desc = "下一项 = 本项 + 本项各位数字之和"

        terms = terms[:5]
        clues = [
            f"石板上刻着一列数字：{'、'.join(str(t) for t in terms)}、？",
            f"数列由同一条规则生成，规则只涉及加、减、乘中的一到两种运算。",
            f"目标：求出第 6 项。{ '提示：先计算相邻两项的差，再看差的变化' if difficulty > 60 else ''}".strip(),
        ]
        if difficulty <= 35:
            clues.insert(2, f"有人用炭笔在旁边写下一行小字：「{rule_desc}」。")
        if difficulty >= 61:
            clues.append("注意：数列中可能存在与主线无关的干扰信息，但所有项都符合同一条规则。")

        hints = [
            {"level": 1, "text": "先把相邻两项的差（或比）都算出来，写在纸上再看规律。", "penalty": 0.20},
            {"level": 2, "text": f"关键规律：{rule_desc}。用这条规律去验证前面每一项。", "penalty": 0.15},
            {"level": 3, "text": f"第 5 项是 {terms[-1]}，按规律再推一步即可。", "penalty": 0.10},
        ]
        steps = list(explanation) + [f"因此第 6 项为 {answer}。"]
        if not explanation:
            steps = [f"验证可得第 6 项为 {answer}。"]
        return {
            "title": f"{self._rng.choice(['沉默的','低语的','锈蚀的'])}{self._rng.choice(['数列','刻度','密码盘'])}",
            "objective": "墙上的数字会随火光改变位置，唯有推出下一项，石门才会打开。",
            "clues": clues,
            "answer": str(answer),
            "answer_aliases": _numeric_aliases(answer),
            "solution_steps": steps,
            "hints": hints,
            "tags": ["数字", "数列", theme],
        }

    # -------------------------------------------------------------- cipher
    def _forge_cipher(self, *, theme: str, ctx: dict[str, list[str]], difficulty: int) -> dict[str, Any]:
        rng = self._rng
        a = rng.choice([3, 7, 9])
        b = rng.randrange(0, 10)
        digits = 3 if difficulty <= 40 else 4 if difficulty <= 75 else 5
        plain = str(rng.randint(1, 9)) + "".join(str(rng.randrange(0, 10)) for _ in range(digits - 1))
        cipher = "".join(str((int(d) * a + b) % 10) for d in plain)
        inv = pow(a, -1, 10)
        decoded = "".join(str(((int(c) - b) * inv) % 10) for c in cipher)

        clues = [
            f"锁盘上显示着一串密文：{cipher}",
            f"钥匙柄上刻着加密规则：对每一位数字 d，计算 (d × {a} + {b}) mod 10，所得结果依次拼成密文。",
            "锁盘要求输入等长的明文数字串，前导零必须保留。",
        ]
        if difficulty >= 61:
            clues.append("注意：乘法的逆运算不是除法，而是在模 10 意义下乘以乘数 a 的逆元。")
        if difficulty > 80:
            clues.append(f"石壁上另有一行小字：「乘数 {a} 的逆元，是让 {a} × x ≡ 1 (mod 10) 成立的那个 x。」")

        hints = [
            {"level": 1, "text": "逐位处理：先把加密时最后一步加上去的数减掉，再处理乘法。", "penalty": 0.20},
            {"level": 2, "text": f"对每一位先用 (密文位 - {b}) mod 10，再乘以 {a} 在模 10 下的逆元 {inv}。", "penalty": 0.15},
            {"level": 3, "text": f"明文的前两位是 {plain[0]} 和 {plain[1]}，据此验证你的逆运算是否正确。", "penalty": 0.10},
        ]
        return {
            "title": f"{rng.choice(['铜锁','密码盘','九宫锁'])}的第{_cn_num(digits)}位",
            "objective": "你必须解出这串数字锁的明文，才能让机关停止倒计时。",
            "clues": clues,
            "answer": plain,
            "answer_aliases": [plain, " ".join(plain), "-".join(plain)],
            "solution_steps": [
                f"加密公式为 c = (d × {a} + {b}) mod 10，需反解 d。",
                f"先做减法：(c - {b}) mod 10。",
                f"再乘以 {a} 的逆元 {inv}：d = ((c - {b}) × {inv}) mod 10。",
                f"逐位反解得到明文 {decoded}。",
            ],
            "hints": hints,
            "tags": ["密码", "模运算", theme],
        }

    # ---------------------------------------------------------- logic order
    def _forge_logic_order(self, *, theme: str, ctx: dict[str, list[str]], difficulty: int) -> dict[str, Any]:
        rng = self._rng
        pool = ["青铜", "白银", "黄金", "铂金", "星辉", "赤铁"]
        count = 3 if difficulty <= 35 else 4 if difficulty <= 75 else 5
        names = rng.sample(pool, count)
        truth = names[:]
        rng.shuffle(truth)

        chosen: list[dict[str, Any]] = []
        # 1) start from a couple of "soft" clues so the puzzle is not a bare chain
        soft = [c for c in self._logic_clues(truth, count) if c["kind"] != "before"]
        rng.shuffle(soft)
        for clue in soft[: 1 if count == 3 else 2]:
            chosen.append(clue)
        # 2) add ordering clues until the solution is provably unique
        for i in range(count - 1):
            if _unique_solution(truth, chosen):
                break
            chosen.append({"kind": "before", "i": i, "text": f"「{truth[i]}」在「{truth[i + 1]}」之前。"})
        # 3) make sure it is unique even in edge cases, then add one redundant clue
        for i in range(count - 1):
            if _unique_solution(truth, chosen):
                break
            if not any(c["kind"] == "before" and c.get("i") == i for c in chosen):
                chosen.append({"kind": "before", "i": i, "text": f"「{truth[i]}」在「{truth[i + 1]}」之前。"})
        for extra in soft:
            if extra not in chosen and _unique_solution(truth, chosen + [extra]):
                chosen.append(extra)
                break

        clue_text = [c["text"] for c in chosen]
        answer = "→".join(truth)
        hints = [
            {"level": 1, "text": "先挑出方向最明确的那条线索，用它锁定一个位置，再逐条排除。", "penalty": 0.20},
            {"level": 2, "text": "「不是第一个 / 不是最后一个」这类否定线索留到候选变少后再用，效率最高。", "penalty": 0.15},
            {"level": 3, "text": f"排在第一位的其实是「{truth[0]}」，其余位置按线索排除即可。", "penalty": 0.10},
        ]
        steps = []
        for i in range(1, len(chosen) + 1):
            remaining = _count_solutions(truth, chosen[:i])
            steps.append(f"加入第 {i} 条线索后，符合条件的排列只剩 {remaining} 种。")
        steps.append(f"唯一满足全部线索的顺序是：{answer}。")
        return {
            "title": f"{rng.choice(['祭坛', '阶梯', '星盘'])}上的{rng.choice(['次序', '排位', '座次'])}",
            "objective": "只有按正确顺序摆放徽章，祭坛才会回应。",
            "clues": clue_text,
            "answer": answer,
            "answer_aliases": [answer.replace("→", sep) for sep in ["-", " ", "、", "，"]],
            "solution_steps": steps,
            "hints": hints,
            "tags": ["逻辑", "排序", theme],
        }

    def _logic_clues(self, truth: list[str], count: int) -> list[dict[str, Any]]:
        clues: list[dict[str, Any]] = []
        for i in range(count - 1):
            clues.append({"kind": "before", "i": i, "text": f"「{truth[i]}」在「{truth[i + 1]}」之前。"})
        for i in range(count):
            if truth.index(truth[i]) != 0:
                clues.append({"kind": "not_first", "i": i, "text": f"「{truth[i]}」不是第一个。"})
            if truth.index(truth[i]) != count - 1:
                clues.append({"kind": "not_last", "i": i, "text": f"「{truth[i]}」不是最后一个。"})
        for i in range(count - 1):
            clues.append({"kind": "next", "i": i, "text": f"「{truth[i]}」紧挨在「{truth[i + 1]}」之前。"})
        return clues

    # -------------------------------------------------------------- riddle
    def _forge_riddle(self, *, theme: str, ctx: dict[str, list[str]], difficulty: int, kind: str) -> dict[str, Any]:
        rng = self._rng
        bank = [r for r in RIDDLE_BANK if r["kind"] == kind]
        if difficulty <= 40:
            pool = [r for r in bank if r["level"] <= 2]
        elif difficulty <= 70:
            pool = [r for r in bank if 2 <= r["level"] <= 3]
        else:
            pool = [r for r in bank if r["level"] >= 3]
        entry = rng.choice(pool or bank)
        hints = [
            {"level": 1, "text": f"它不是抽象概念，而是一件具体的东西，属于「{entry['category']}」这一类。", "penalty": 0.20},
            {"level": 2, "text": entry["hint2"], "penalty": 0.15},
            {"level": 3, "text": entry["hint3"], "penalty": 0.10},
        ]
        return {
            "title": f"{rng.choice(['雾中','灯下','匣中'])}的{entry['category']}",
            "objective": f"墙面浮现出一段谜面，你必须说出它所指之物。",
            "clues": [
                entry["question"],
                "谜底是一个汉字，直接输入这个字即可。" if kind == "wordplay" else "谜底是一个具体名词，一到四个字。",
                "谜面中的每个意象都对应谜底的一个真实特征。",
            ],
            "answer": entry["answer"],
            "answer_aliases": entry.get("aliases", []),
            "solution_steps": entry["steps"],
            "hints": hints,
            "tags": ["谜语", entry["category"], theme],
        }

    # ------------------------------------------------------------- pattern
    def _forge_pattern(self, *, theme: str, ctx: dict[str, list[str]], difficulty: int) -> dict[str, Any]:
        rng = self._rng
        shapes = ["○", "△", "□", "◇"]
        names = {"○": "圆形", "△": "三角形", "□": "正方形", "◇": "菱形"}
        cycle = rng.sample(shapes, 3)
        # legend: every shape maps to a digit; the fourth shape is a distractor
        legend_shapes = shapes[:]
        rng.shuffle(legend_shapes)
        mapping = {shape: index + 1 for index, shape in enumerate(legend_shapes)}
        grid = [[cycle[(r + c) % 3] for c in range(3)] for r in range(3)]
        miss_row, miss_col = rng.randrange(3), rng.randrange(3)
        answer_shape = grid[miss_row][miss_col]
        answer = str(mapping[answer_shape])
        rows = []
        for r in range(3):
            cells = ["?" if (r == miss_row and c == miss_col) else grid[r][c] for c in range(3)]
            rows.append("  ".join(cells))
        legend = "   ".join(f"{shape}={mapping[shape]}" for shape in legend_shapes)
        diagram = "\n".join(rows) + "\n" + legend
        clues = [
            "墙上的铜盘刻着 3×3 的符号格，其中一格被磨成了「?」（见上图，下方是符号与数字的对照）。",
            "每一行、每一列都恰好出现三种符号各一次，没有重复。",
            "机关要求输入「?」代表的数字。",
        ]
        hints = [
            {"level": 1, "text": "先看「?」所在的那一行或那一列，找找缺了哪种符号。", "penalty": 0.20},
            {"level": 2, "text": "每一行、每一列都刚好是三种造型各出现一次，用这个规律补全。", "penalty": 0.15},
            {"level": 3, "text": f"缺的是「{names[answer_shape]}」，对照图例下方的数字，第一位就是它的编号。", "penalty": 0.10},
        ]
        return {
            "title": rng.choice(["铜盘的缺口", "九宫符号锁", "磨花的圆盘"]),
            "narrative": "",
            "objective": "墙上嵌着一块铜盘，缺了一格符号，旁边的数字对照表或许能告诉你机关密码。",
            "diagram": diagram,
            "clues": clues,
            "answer": answer,
            "answer_aliases": [answer, _cn_num(int(answer))],
            "solution_steps": [
                "观察「?」所在的行与列，用「每行每列三种符号各一次」找出缺失的符号。",
                f"缺失的符号是「{names[answer_shape]}」。",
                f"对照图例，该符号对应的数字是 {answer}。",
            ],
            "hints": hints,
            "tags": ["符号", "图案", theme],
        }

    # --------------------------------------------------------- observation
    def _forge_observation(self, *, theme: str, ctx: dict[str, list[str]], difficulty: int) -> dict[str, Any]:
        rng = self._rng
        symbols = ["★", "☆", "○", "△", "□", "◇"]
        names = {"★": "实心星", "☆": "空心星", "○": "圆形", "△": "三角形", "□": "正方形", "◇": "菱形"}
        target = rng.choice(["★", "○", "△"])
        rows = 2 if difficulty <= 40 else 3
        cols = 5 if difficulty <= 60 else 6
        grid = [[rng.choice(symbols) for _ in range(cols)] for _ in range(rows)]
        grid[0][0] = target  # guarantee at least one
        # add a few repeats so the count is non-trivial but bounded
        for _ in range(max(1, difficulty // 25)):
            grid[rng.randrange(rows)][rng.randrange(cols)] = target
        count = sum(row.count(target) for row in grid)
        diagram = "\n".join(" ".join(row) for row in grid)
        clues = [
            "墙上的壁画里画着成排的符号（见上图），其中一种被多描了几笔。",
            f"请数出「{names[target]}」在图里出现了多少次。",
            "壁画的符号只是干扰，只数题目指定的那一种。",
        ]
        hints = [
            {"level": 1, "text": "从上到下、从左到右逐行数，别跳格。", "penalty": 0.20},
            {"level": 2, "text": f"只数「{names[target]}」，其他形状一律忽略。", "penalty": 0.15},
            {"level": 3, "text": f"第一行里就有 {grid[0].count(target)} 个，剩下的在下面几行。", "penalty": 0.10},
        ]
        return {
            "title": rng.choice(["壁画上的记号", "数一数符号", "暗格里的图案"]),
            "narrative": "",
            "objective": f"机关需要你报出壁画上「{names[target]}」的数量。",
            "diagram": diagram,
            "clues": clues,
            "answer": str(count),
            "answer_aliases": [str(count), _cn_num(count)],
            "solution_steps": [
                "把图按行拆开，逐行检查每个符号。",
                f"逐行累加「{names[target]}」的数量，得到 {count}。",
            ],
            "hints": hints,
            "tags": ["观察", "计数", theme],
        }

    # --------------------------------------------------------- combination
    def _forge_combination(self, *, theme: str, ctx: dict[str, list[str]], difficulty: int) -> dict[str, Any]:
        rng = self._rng
        items = ["火柴", "蜡烛", "铜线", "旧电池", "生锈的钥匙", "玻璃瓶"]
        picked = rng.sample(items, 3)
        # pick a target item and a reasonable mechanism clue for it
        catalog = {
            "火柴": ("需要点燃某样东西时，它最先派上用场。", "暗格里只有一盒受潮的火柴。"),
            "蜡烛": ("它能发出光，但必须有人先把它点着。", "抽屉里躺着一根没点燃的蜡烛。"),
            "铜线": ("把断开的电路接起来，靠的是它。", "台面上散落着一截铜线。"),
            "旧电池": ("机器的指示灯不亮，它可能已经没有电了。", "地上滚着一节旧电池。"),
            "生锈的钥匙": ("锁孔被锈住了，硬拧只会把钥匙拧断。", "门边挂着一把生锈的钥匙。"),
            "玻璃瓶": ("要装下某种东西，你需要一个容器。", "墙角立着一只空玻璃瓶。"),
        }
        target = rng.choice(picked)
        numbering = {item: index + 1 for index, item in enumerate(picked)}
        diagram = "[1]      [2]      [3]"
        clues = [
            "桌上摆着三样东西（见上方编号：[1]、[2]、[3]），墙上的机关还等着被启动。",
            "机关旁刻着一行小字：" + catalog[target][0],
            "提示：先看看每样东西能做什么，再决定拿起哪一件。",
        ]
        order_text = "、".join(f"[{numbering[item]}] {item}" for item in picked)
        hints = [
            {"level": 1, "text": "先想清楚机关现在缺什么，再找对应的工具。", "penalty": 0.20},
            {"level": 2, "text": "留意每件物品本身的用途，而不是它现在的样子。", "penalty": 0.15},
            {"level": 3, "text": f"机关需要的是能「{catalog[target][1].rstrip('。')}」的东西。", "penalty": 0.10},
        ]
        return {
            "title": rng.choice(["桌上的三件东西", "机关该用什么", "先拿哪一件"]),
            "narrative": "",
            "objective": "机关卡住了，你得从桌上三件东西里挑一件来启动它。",
            "diagram": diagram,
            "clues": clues + [f"编号对应：{order_text}。"],
            "answer": target,
            "answer_aliases": [target, str(numbering[target])],
            "solution_steps": [
                "读机关旁的小字，判断它此刻需要什么功能。",
                f"在三件物品里，只有「{target}」满足这个功能。",
                f"因此应选择 {target}（编号 {numbering[target]}）。",
            ],
            "hints": hints,
            "tags": ["道具", "机关", theme],
        }

    # ---------------------------------------------------------------- doc
    def _to_doc(
        self,
        puzzle: GeneratedPuzzle,
        *,
        locale: str,
        source: str,
        model: str | None,
        theme: str,
    ) -> dict[str, Any]:
        now = utcnow()
        ordered = sorted(
            puzzle.hints, key=lambda h: int(h.get("level", 1) or 1)
        )
        hints = []
        for idx, raw in enumerate(ordered[:3]):
            level = idx + 1
            hints.append(
                {
                    "level": level,
                    "text": str(raw.get("text", "")).strip() or f"再读一遍第 {level} 条线索。",
                    "penalty": HINT_PENALTIES[level - 1],
                    "spoiler": level >= 3,
                }
            )
        while len(hints) < 3:
            level = len(hints) + 1
            hints.append(
                {
                    "level": level,
                    "text": f"重新检查线索之间的顺序：先确定最严格的一条，再逐步排除。",
                    "penalty": HINT_PENALTIES[level - 1],
                    "spoiler": level >= 3,
                }
            )
        doc = {
            "_id": new_id("pz"),
            "title": truncate(puzzle.title, 40),
            "narrative": puzzle.narrative,
            "type": puzzle.type.value,
            "difficulty": int(puzzle.difficulty),
            "rating": difficulty_to_rating(puzzle.difficulty),
            "diagram": _sanitize_diagram(puzzle.diagram),
            "clues": puzzle.clues,
            "answer": puzzle.answer.strip(),
            "answer_aliases": [a.strip() for a in puzzle.answer_aliases if a.strip()],
            "solution_steps": puzzle.solution_steps,
            "hints": hints,
            "tags": puzzle.tags[:6],
            "locale": locale,
            "estimated_seconds": puzzle.estimated_seconds,
            "source": source,
            "model": model,
            "prompt_version": PROMPT_VERSION if source == "llm" else None,
            "theme": theme,
            "status": "active",
            "created_at": now,
            "stats": {
                "attempts": 0,
                "solves": 0,
                "total_seconds": 0.0,
                "hint_attempts": 0,
                "quality_sum": 0.0,
                "quality_count": 0,
            },
        }
        stored = self._store.insert(self.COLLECTION, doc)
        log.info(
            "puzzle generated id=%s type=%s difficulty=%s source=%s",
            stored["_id"], stored["type"], stored["difficulty"], source,
        )
        return stored


_DIAGRAM_ALLOWED = set(
    " \t" + "abcdefghijklmnopqrstuvwxyzABCDEFGHIJKLMNOPQRSTUVWXYZ0123456789"
    "□○△◇★☆●▲■·▪▫╳✕✗✓✔═│─┌┐└┘├┤┬┴┼←→↑↓←→"
    "+-=|_/\\.,:;[](){}<>!?#'\"@$%&*~"
)


def _sanitize_diagram(raw: str) -> str:
    """Keep the diagram renderable by the monospace HUD: no CJK, no wall of text."""
    lines: list[str] = []
    for line in str(raw or "").replace("\r", "\n").split("\n")[:10]:
        cleaned = "".join(ch if ch in _DIAGRAM_ALLOWED else " " for ch in line)
        cleaned = cleaned.rstrip()
        if len(cleaned) > 42:
            cleaned = cleaned[:42].rstrip()
        lines.append(cleaned)
    while lines and not lines[-1].strip():
        lines.pop()
    return "\n".join(lines)


def _numeric_aliases(value: int | str) -> list[str]:
    text = str(value).strip()
    aliases = [text]
    if text.isdigit() and len(text) <= 3:
        aliases.append(_cn_num(int(text)))
    return aliases


def _cn_num(value: int) -> str:
    digits = "零一二三四五六七八九"
    if value < 10:
        return digits[value]
    if value < 20:
        return "十" + (digits[value % 10] if value % 10 else "")
    if value < 100:
        return digits[value // 10] + "十" + (digits[value % 10] if value % 10 else "")
    return str(value)


def _solutions(nodes: list[str], clues: list[dict[str, Any]]) -> list[tuple[str, ...]]:
    found = []
    for perm in permutations(nodes):
        ok = True
        for clue in clues:
            kind = clue["kind"]
            i = clue.get("i", 0)
            if kind == "pos":
                ok = perm.index(nodes[i]) == i
            elif kind == "before":
                ok = perm.index(nodes[i]) < perm.index(nodes[i + 1])
            elif kind == "next":
                ok = perm.index(nodes[i]) + 1 == perm.index(nodes[i + 1])
            elif kind == "not_first":
                ok = perm.index(nodes[i]) != 0
            elif kind == "not_last":
                ok = perm.index(nodes[i]) != len(nodes) - 1
            if not ok:
                break
        if ok:
            found.append(perm)
    return found


def _count_solutions(nodes: list[str], clues: list[dict[str, Any]]) -> int:
    return len(_solutions(nodes, clues))


def _unique_solution(nodes: list[str], clues: list[dict[str, Any]]) -> bool:
    return _count_solutions(nodes, clues) == 1


RIDDLE_BANK: list[dict[str, Any]] = [
    {
        "kind": "riddle", "level": 1, "category": "日常物品",
        "question": "有面没有口，有脚没有手，虽有四只脚，自己不会走。",
        "answer": "桌子",
        "aliases": ["桌", "书桌"],
        "hint2": "它最常见的用途是让人把东西放在上面。",
        "hint3": "谜底第一个字是「桌」。",
        "steps": ["「有面没有口」指它有平整的台面", "「有脚没有手」指四条支撑腿", "四脚不能行走，说明是家具，答案为桌子。"],
    },
    {
        "kind": "riddle", "level": 1, "category": "自然现象",
        "question": "千条线，万条线，掉到水里看不见。",
        "answer": "雨",
        "aliases": ["雨水", "下雨"],
        "hint2": "它从天而降，落进水面就消失了。",
        "hint3": "谜底是一个字，和天气有关。",
        "steps": ["「千条线万条线」形容密集的细长形态", "掉进水里看不见，说明与水泥沙无别", "答案为雨。"],
    },
    {
        "kind": "riddle", "level": 2, "category": "日常物品",
        "question": "白天躲起来，晚上才出来，照亮别人，燃烧自己。",
        "answer": "蜡烛",
        "aliases": ["烛", "蜡"],
        "hint2": "它需要被点燃才工作，而且会越来越短。",
        "hint3": "谜底第一个字是「蜡」。",
        "steps": ["晚上才使用，说明是照明工具", "燃烧自己、照亮别人，说明它会消耗自身", "答案为蜡烛。"],
    },
    {
        "kind": "riddle", "level": 2, "category": "自然物",
        "question": "小时穿黑衣，大时穿绿袍，水里过日子，岸上来睡觉。",
        "answer": "青蛙",
        "aliases": ["蛙"],
        "hint2": "它小时候有尾巴，长大后没有。",
        "hint3": "谜底第一个字是「青」。",
        "steps": ["黑衣指蝌蚪", "绿袍、水陆两栖指成体", "答案为青蛙。"],
    },
    {
        "kind": "riddle", "level": 2, "category": "工具",
        "question": "有嘴不说话，有脚不走路，天天靠墙站，专把门来看。",
        "answer": "扫帚",
        "aliases": ["扫把"],
        "hint2": "它被用来清理地面。",
        "hint3": "谜底第一个字是「扫」。",
        "steps": ["靠墙站立、有柄有毛", "用于清扫，答案为扫帚。"],
    },
    {
        "kind": "riddle", "level": 3, "category": "抽象物",
        "question": "看不见，摸不着，没有脚却能走遍天下，没有嘴却能传递消息。",
        "answer": "风",
        "aliases": ["风儿", "空气"],
        "hint2": "它让树叶动，也让帆船前进。",
        "hint3": "谜底是一个字，与空气流动有关。",
        "steps": ["看不见摸不着，指气体", "能走遍天下、传递消息，指空气流动带来的效果", "答案为风。"],
    },
    {
        "kind": "riddle", "level": 3, "category": "抽象物",
        "question": "早上四条腿，中午两条腿，晚上三条腿。",
        "answer": "人",
        "aliases": ["人类", "人生"],
        "hint2": "这里的早中晚指的是人生的三个阶段。",
        "hint3": "谜底是一个字，指代你自己。",
        "steps": ["婴儿爬行四条腿", "成年直立两条腿", "老年拄拐三条腿，答案为斯芬克斯之谜的答案：人。"],
    },
    {
        "kind": "wordplay", "level": 1, "category": "字谜",
        "question": "一口咬掉牛尾巴。（打一字）",
        "answer": "告",
        "aliases": [],
        "hint2": "「牛」字的尾巴被去掉后，下面加一个「口」。",
        "hint3": "谜底由「牛」去尾和「口」组合而成。",
        "steps": ["「牛」去掉尾巴一竖变成「午」形", "下面加「口」", "合成「告」。"],
    },
    {
        "kind": "wordplay", "level": 1, "category": "字谜",
        "question": "十张口，一颗心。（打一字）",
        "answer": "思",
        "aliases": [],
        "hint2": "「十」加「口」是「田」，下面再放一颗「心」。",
        "hint3": "谜底由「田」和「心」上下组合。",
        "steps": ["十 + 口 = 田", "田 + 心 上下组合", "得到「思」。"],
    },
    {
        "kind": "wordplay", "level": 2, "category": "字谜",
        "question": "山上还有山。（打一字）",
        "answer": "出",
        "aliases": [],
        "hint2": "两个「山」字上下叠放。",
        "hint3": "谜底就是两个山字摞起来。",
        "steps": ["一个「山」在上，一个在下", "上下叠加即「出」。"],
    },
    {
        "kind": "wordplay", "level": 2, "category": "字谜",
        "question": "一人躲在门里。（打一字）",
        "answer": "闪",
        "aliases": [],
        "hint2": "「门」里面放一个「人」。",
        "hint3": "谜底是门字框中间加一个人。",
        "steps": ["门字框内加「人」", "合成「闪」。"],
    },
    {
        "kind": "wordplay", "level": 3, "category": "字谜",
        "question": "画时圆，写时方，冬时短，夏时长。（打一字）",
        "answer": "日",
        "aliases": ["太阳"],
        "hint2": "它在天上，也出现在每一个白天。",
        "hint3": "谜底是一个独体字，共四画。",
        "steps": ["画太阳是圆的", "写「日」字是方的", "冬天白昼短、夏天白昼长", "答案为日。"],
    },
]
