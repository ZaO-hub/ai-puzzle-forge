"""GPT-4 path coverage.

The OpenAI client is never hit in CI: a stub client is injected into the
gateway so we can verify that (a) valid model output is parsed, validated,
priced and persisted, (b) upstream failures degrade gracefully, and (c) the
generator uses LLM output when available and falls back to the offline forge
on spoiler leaks / invalid payloads.
"""

from __future__ import annotations

import json
import random
from types import SimpleNamespace

import pytest

from app.config import Settings
from app.generator import PuzzleGenerator
from app.llm import LLMGateway
from app.schemas import PuzzleGenerateRequest
from app.storage import MemoryStore


def _usage(prompt_tokens=1000, completion_tokens=1000):
    return SimpleNamespace(prompt_tokens=prompt_tokens, completion_tokens=completion_tokens)


def _response(content: str, usage=_usage()):
    choice = SimpleNamespace(message=SimpleNamespace(content=content))
    return SimpleNamespace(choices=[choice], usage=usage)


class StubCompletions:
    def __init__(self, content: str = "", error: Exception | None = None) -> None:
        self.content = content
        self.error = error
        self.calls = 0

    def create(self, **kwargs):
        self.calls += 1
        if self.error is not None:
            raise self.error
        return _response(self.content)


class StubClient:
    def __init__(self, content: str = "", error: Exception | None = None) -> None:
        self.chat = SimpleNamespace(completions=StubCompletions(content, error))


VALID_PUZZLE = {
    "title": "星门密码",
    "narrative": "你是前哨站工程师，必须破解数字锁才能重启即将停摆的星门。",
    "type": "cipher",
    "difficulty": 55,
    "clues": ["锁盘密文：1234", "规则：每一位加一后取个位"],
    "answer": "2345",
    "answer_aliases": ["2345"],
    "solution_steps": ["每一位加一", "1234 -> 2345"],
    "hints": [
        {"level": 1, "text": "先看每一位数字如何变化"},
        {"level": 2, "text": "每一位都加一"},
        {"level": 3, "text": "答案是 2345"},
    ],
    "tags": ["密码", "模运算"],
    "estimated_seconds": 120,
}


@pytest.fixture()
def settings(tmp_path):
    return Settings(
        env="test",
        storage="memory",
        llm_provider="openai",
        openai_api_key="sk-test",
        llm_max_retries=0,
        data_dir=tmp_path,
    )


def _gateway(settings, content="", error=None, monkeypatch=None) -> LLMGateway:
    if monkeypatch is not None:
        monkeypatch.setattr("app.llm.time.sleep", lambda _s: None)
    gateway = LLMGateway(settings, MemoryStore())
    gateway._client = StubClient(content, error)
    return gateway


def test_complete_json_parses_and_prices(settings, monkeypatch):
    gateway = _gateway(settings, json.dumps({"ok": True, "answer": "42"}), monkeypatch=monkeypatch)
    result = gateway.complete_json(system="sys", user="usr", purpose="puzzle.generate")
    assert result is not None
    assert result.data == {"ok": True, "answer": "42"}
    assert result.provider == "openai"
    assert result.prompt_tokens == 1000 and result.completion_tokens == 1000
    assert result.cost_usd == pytest.approx(1000 / 1e6 * 2.5 + 1000 / 1e6 * 10, abs=1e-9)

    summary = gateway.usage_summary()
    assert summary["calls"] == 1
    assert summary["failed"] == 0


def test_complete_json_degrades_on_upstream_failure(settings, monkeypatch):
    gateway = _gateway(settings, error=RuntimeError("quota exceeded"), monkeypatch=monkeypatch)
    result = gateway.complete_json(system="sys", user="usr", purpose="puzzle.generate")
    assert result is None
    summary = gateway.usage_summary()
    assert summary["calls"] == 1
    assert summary["failed"] == 1


def test_complete_json_recovers_from_fenced_json(settings, monkeypatch):
    raw = "```json\n" + json.dumps({"a": 1}) + "\n```"
    gateway = _gateway(settings, raw, monkeypatch=monkeypatch)
    result = gateway.complete_json(system="sys", user="usr", purpose="test")
    assert result is not None
    assert result.data == {"a": 1}


def test_generator_uses_llm_output(settings, monkeypatch):
    store = MemoryStore()
    gateway = LLMGateway(settings, store)
    gateway._client = StubClient(json.dumps(VALID_PUZZLE, ensure_ascii=False))
    generator = PuzzleGenerator(settings, store, gateway, rng=random.Random(1))

    outcome = generator.generate(
        PuzzleGenerateRequest(theme="星际拓荒", puzzle_type="cipher", difficulty=55)
    )
    assert outcome.source == "llm"
    assert outcome.fallback_reason is None
    assert outcome.doc["title"] == "星门密码"
    assert outcome.doc["answer"] == "2345"
    assert outcome.doc["model"] == "gpt-4o"
    assert outcome.doc["source"] == "llm"
    assert [h["level"] for h in outcome.doc["hints"]] == [1, 2, 3]


def test_generator_falls_back_when_answer_leaks(settings, monkeypatch):
    store = MemoryStore()
    gateway = LLMGateway(settings, store)
    leaking = dict(VALID_PUZZLE, narrative="答案是2345，快写下来。")
    gateway._client = StubClient(json.dumps(leaking, ensure_ascii=False))
    generator = PuzzleGenerator(settings, store, gateway, rng=random.Random(2))

    outcome = generator.generate(
        PuzzleGenerateRequest(theme="星际拓荒", puzzle_type="cipher", difficulty=55)
    )
    assert outcome.source == "offline"
    assert outcome.fallback_reason == "llm_unavailable_or_invalid"


def test_generator_falls_back_on_invalid_schema(settings, monkeypatch):
    store = MemoryStore()
    gateway = LLMGateway(settings, store)
    gateway._client = StubClient(json.dumps({"title": "missing everything"}))
    generator = PuzzleGenerator(settings, store, gateway, rng=random.Random(3))

    outcome = generator.generate(
        PuzzleGenerateRequest(theme="古墓探险", puzzle_type="riddle", difficulty=40)
    )
    assert outcome.source == "offline"


def test_llm_gateway_reports_available_state(settings):
    offline = Settings(env="test", storage="memory", llm_provider="local", data_dir=settings.data_dir)
    from app.llm import LLMGateway as _Gateway

    offline_gateway = _Gateway(offline, MemoryStore())
    assert offline_gateway.available is False
    assert offline_gateway.mode == "offline-forge"

    enabled = Settings(
        env="test",
        storage="memory",
        llm_provider="openai",
        openai_api_key="sk-test",
        data_dir=settings.data_dir,
    )
    gateway = LLMGateway(enabled, MemoryStore())
    assert gateway.available is True
    assert gateway.mode == "gpt-4o"


def test_deepseek_provider_is_resolved_from_key(tmp_path):
    settings = Settings(
        env="test",
        storage="memory",
        llm_provider="auto",
        deepseek_api_key="sk-deepseek",
        data_dir=tmp_path,
    )
    assert settings.resolved_provider == "deepseek"
    assert settings.resolved_base_url == "https://api.deepseek.com"
    assert settings.resolved_model == "deepseek-flash"

    gateway = LLMGateway(settings, MemoryStore())
    assert gateway.available is True
    assert gateway.mode == "deepseek-flash"
