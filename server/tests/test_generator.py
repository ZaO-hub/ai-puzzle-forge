import random

import pytest

from app.config import Settings
from app.generator import PuzzleGenerator
from app.llm import LLMGateway
from app.schemas import PuzzleGenerateRequest, PuzzleType
from app.storage import MemoryStore
from app.utils import normalize_answer
from app.verification import is_correct


@pytest.fixture()
def generator(tmp_path):
    settings = Settings(env="test", storage="memory", llm_provider="local", data_dir=tmp_path)
    store = MemoryStore()
    return PuzzleGenerator(settings, store, LLMGateway(settings, store), rng=random.Random(7))


@pytest.mark.parametrize("difficulty", [15, 50, 85])
@pytest.mark.parametrize("puzzle_type", [t.value for t in PuzzleType])
def test_every_type_is_solvable_and_complete(generator, difficulty, puzzle_type):
    request = PuzzleGenerateRequest(
        theme="古墓探险", puzzle_type=puzzle_type, difficulty=difficulty
    )
    outcome = generator.generate(request)
    doc = outcome.doc

    assert doc["type"] == puzzle_type
    assert doc["difficulty"] == difficulty
    assert 700 <= doc["rating"] <= 1500
    assert len(doc["clues"]) >= 2
    assert [h["level"] for h in doc["hints"]] == [1, 2, 3]
    assert [h["penalty"] for h in doc["hints"]] == [0.2, 0.15, 0.1]
    assert doc["answer"]
    assert doc["solution_steps"]
    assert doc["estimated_seconds"] >= 45

    # the answer is accepted by verification, including through aliases
    assert is_correct(doc, doc["answer"])
    for alias in doc["answer_aliases"]:
        assert is_correct(doc, alias)
    assert not is_correct(doc, " definitely-not-the-answer ")

    # no spoiler in narrative or the two cheap hints
    answer = normalize_answer(doc["answer"])
    if len(answer) >= 2:
        assert answer not in normalize_answer(doc["narrative"])
        for hint in doc["hints"][:2]:
            assert answer not in normalize_answer(hint["text"])


def test_logic_order_answer_accepts_separator_variants(generator):
    request = PuzzleGenerateRequest(theme="星际拓荒", puzzle_type="logic_order", difficulty=60)
    doc = generator.generate(request).doc
    assert "→" in doc["answer"]
    assert is_correct(doc, doc["answer"].replace("→", " -> "))
    assert is_correct(doc, doc["answer"].replace("→", "、"))


def test_cipher_answer_length_matches_difficulty(generator):
    for difficulty, digits in ((25, 3), (55, 4), (90, 5)):
        doc = generator.generate(
            PuzzleGenerateRequest(theme="深海遗迹", puzzle_type="cipher", difficulty=difficulty)
        ).doc
        assert len(doc["answer"]) == digits
        assert doc["answer"].isdigit()


def test_generation_is_unique_by_title(generator):
    first = generator.generate(
        PuzzleGenerateRequest(theme="蒸汽朋克", puzzle_type="sequence", difficulty=30)
    ).doc
    second = generator.generate(
        PuzzleGenerateRequest(theme="蒸汽朋克", puzzle_type="sequence", difficulty=30)
    ).doc
    assert first["_id"] != second["_id"]


def test_hints_are_escalating(generator):
    doc = generator.generate(
        PuzzleGenerateRequest(theme="赛博都市", puzzle_type="riddle", difficulty=70)
    ).doc
    texts = [h["text"] for h in doc["hints"]]
    assert len(set(texts)) == 3
    assert sum(h["penalty"] for h in doc["hints"]) == pytest.approx(0.45)
