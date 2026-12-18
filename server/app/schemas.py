"""Pydantic request/response models (the public API contract)."""

from __future__ import annotations

from datetime import datetime
from enum import Enum
from typing import Any, Literal

from pydantic import BaseModel, ConfigDict, Field


class PuzzleType(str, Enum):
    sequence = "sequence"
    cipher = "cipher"
    logic_order = "logic_order"
    riddle = "riddle"
    wordplay = "wordplay"
    pattern = "pattern"
    observation = "observation"
    combination = "combination"


class StrictModel(BaseModel):
    model_config = ConfigDict(extra="forbid", str_strip_whitespace=True)


class LooseModel(BaseModel):
    model_config = ConfigDict(extra="ignore", str_strip_whitespace=True)


# --------------------------------------------------------------------- hints
class Hint(BaseModel):
    level: int = Field(ge=1, le=3)
    text: str
    penalty: float = Field(ge=0, le=1, description="Score/rating penalty for revealing this hint")
    spoiler: bool = False


# ------------------------------------------------------------------- puzzles
class PuzzleGenerateRequest(StrictModel):
    theme: str = Field(default="失落文明", max_length=60)
    puzzle_type: PuzzleType | None = None
    difficulty: int = Field(default=50, ge=1, le=100)
    locale: str = Field(default="zh-CN", max_length=16)
    tags: list[str] = Field(default_factory=list, max_length=8)
    player_id: str | None = Field(default=None, max_length=64)
    avoid_titles: list[str] = Field(default_factory=list, max_length=20)
    include_solution: bool = Field(
        default=False,
        description="Include the answer/solution. Requires the puzzle:admin scope.",
    )


class PuzzleStats(BaseModel):
    attempts: int = 0
    solves: int = 0
    solve_rate: float = 0.0
    avg_seconds: float = 0.0
    hint_rate: float = 0.0
    quality: float = 0.0


class PuzzlePublic(BaseModel):
    id: str
    title: str
    narrative: str
    type: PuzzleType
    difficulty: int = Field(ge=1, le=100)
    rating: float = Field(description="Elo-scale difficulty used by the adaptive engine")
    diagram: str = Field(default="", description="ASCII/Unicode scene sketch (0-10 lines)")
    clues: list[str]
    hints: list[Hint]
    tags: list[str]
    locale: str
    estimated_seconds: int
    source: str
    model: str | None = None
    created_at: datetime
    stats: PuzzleStats = Field(default_factory=PuzzleStats)


class PuzzlePrivate(PuzzlePublic):
    answer: str
    answer_aliases: list[str] = Field(default_factory=list)
    solution_steps: list[str] = Field(default_factory=list)
    prompt_version: str | None = None


class PuzzleListResponse(BaseModel):
    items: list[PuzzlePublic]
    total: int
    limit: int
    offset: int


class RevealResponse(BaseModel):
    puzzle_id: str
    answer: str
    answer_aliases: list[str]
    solution_steps: list[str]


class PuzzleRateRequest(StrictModel):
    score: int = Field(ge=1, le=5, description="1 = poor, 5 = excellent")
    comment: str | None = Field(default=None, max_length=500)


# ------------------------------------------------------------------ sessions
class SessionCreateRequest(StrictModel):
    player_id: str = Field(min_length=1, max_length=64)
    mode: Literal["story", "practice", "endless"] = "story"
    size: int = Field(default=5, ge=1, le=10)
    theme: str | None = Field(default=None, max_length=60)
    difficulty_offset: int = Field(default=0, ge=-30, le=30)


class AnswerSubmission(StrictModel):
    puzzle_id: str
    answer: str = Field(max_length=2000)
    time_spent_seconds: float = Field(default=0, ge=0, le=7200)
    hints_used: int = Field(default=0, ge=0, le=3)


class AttemptResult(BaseModel):
    attempt_id: str
    puzzle_id: str
    correct: bool
    feedback: str
    score: float = Field(description="0-100 attempt score after hint penalties")
    hints_used: int
    time_spent_seconds: float
    rating_before: float
    rating_after: float
    rating_delta: float
    streak: int
    explanation: str | None = None
    next_puzzle: PuzzlePublic | None = None
    session_complete: bool = False


class SessionPublic(BaseModel):
    id: str
    player_id: str
    mode: str
    status: str
    current_index: int
    puzzle_ids: list[str]
    puzzles: list[PuzzlePublic]
    target_rating: float
    created_at: datetime
    completed_at: datetime | None = None


class HintRequest(StrictModel):
    puzzle_id: str
    level: int | None = Field(
        default=None, ge=1, le=3, description="Omit to auto-escalate to the next hint level"
    )


class HintResponse(BaseModel):
    puzzle_id: str
    level: int
    text: str
    penalty: float
    total_penalty: float
    hints_used: int
    max_level: int = 3


# ------------------------------------------------------------------- players
class PlayerProfile(BaseModel):
    player_id: str
    rating: float
    confidence: float = Field(ge=0, le=1)
    attempts: int
    solved: int
    solve_rate: float
    streak: int
    best_streak: int
    avg_seconds: float
    preferred_tags: list[str]
    rank_label: str
    created_at: datetime
    updated_at: datetime


class Recommendation(BaseModel):
    puzzle_id: str
    title: str
    difficulty: int
    rating: float
    reason: str
    score: float


class RecommendationResponse(BaseModel):
    player_id: str
    target_rating: float
    items: list[Recommendation]


# ----------------------------------------------------------------- telemetry
class EventIn(LooseModel):
    name: str = Field(max_length=64, description="Empty names are rejected per-event, not as a batch")
    player_id: str | None = Field(default=None, max_length=64)
    session_id: str | None = Field(default=None, max_length=64)
    puzzle_id: str | None = Field(default=None, max_length=64)
    payload: dict[str, Any] = Field(default_factory=dict)
    client_ts: datetime | None = None


class EventBatch(StrictModel):
    events: list[EventIn] = Field(min_length=1, max_length=200)


class EventBatchResponse(BaseModel):
    accepted: int
    rejected: int


# ----------------------------------------------------------------- analytics
class DailyPoint(BaseModel):
    date: str
    sessions: int
    attempts: int
    solves: int
    players: int


class OverviewResponse(BaseModel):
    generated_puzzles: int
    active_puzzles: int
    active_players: int
    sessions: int
    attempts: int
    solve_rate: float
    avg_attempt_seconds: float
    hint_rate: float
    llm_calls: int
    llm_cost_usd: float
    p95_latency_ms: float
    daily: list[DailyPoint]
    top_tags: list[dict[str, Any]]


class PuzzleAnalyticsResponse(BaseModel):
    puzzle_id: str
    attempts: int
    solves: int
    solve_rate: float
    avg_seconds: float
    hint_rate: float
    expected_solve_rate: float
    calibration_delta: float
    rating: float
    difficulty: int
    quality: float


class CalibrationRow(BaseModel):
    puzzle_id: str
    title: str
    attempts: int
    expected_solve_rate: float
    observed_solve_rate: float
    delta: float
    rating: float


class CalibrationResponse(BaseModel):
    rows: list[CalibrationRow]
    mean_abs_delta: float


# --------------------------------------------------------------------- admin
class ApiKeyCreateRequest(StrictModel):
    name: str = Field(min_length=1, max_length=64)
    role: Literal["unity-client", "content-designer", "analyst", "admin"] | None = None
    scopes: list[str] = Field(default_factory=list)
    expires_days: int | None = Field(default=None, ge=1, le=3650)


class ApiKeyPublic(BaseModel):
    id: str
    name: str
    role: str | None = None
    scopes: list[str]
    created_at: datetime
    last_used_at: datetime | None = None
    expires_at: datetime | None = None
    revoked: bool = False


class ApiKeyCreated(BaseModel):
    api_key: str = Field(description="Returned once. Store it in a secret manager.")
    key: ApiKeyPublic
    note: str = "包含明文密钥，仅此一次返回，请立即保存。"


class MetaResponse(BaseModel):
    app: str
    version: str
    env: str
    storage: str
    llm_mode: str
    puzzle_types: list[str]
    locales: list[str]
    themes: list[str]
    scopes: list[str]
    rate_limit_per_minute: int
    docs_url: str


class HealthResponse(BaseModel):
    status: str
    version: str
    storage: str
    storage_ok: bool
    llm_mode: str
    uptime_seconds: float
