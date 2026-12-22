"""Dependency container: one place that wires the object graph."""

from __future__ import annotations

from dataclasses import dataclass

from .analytics import AnalyticsService
from .config import Settings
from .generator import PuzzleGenerator
from .llm import LLMGateway
from .nightgen.service import NightgenService
from .players import PlayerService
from .recommend import Recommender
from .runs.service import RunService
from .sandbox import SandboxService
from .security import ApiKeyService, RateLimiter
from .sessions import SessionService
from .storage import Store, build_store


@dataclass
class Container:
    settings: Settings
    store: Store
    auth: ApiKeyService
    limiter: RateLimiter
    llm: LLMGateway
    generator: PuzzleGenerator
    players: PlayerService
    recommender: Recommender
    sessions: SessionService
    analytics: AnalyticsService
    runs: RunService
    nightgen: NightgenService
    sandbox: SandboxService


def build_container(settings: Settings) -> Container:
    store = build_store(settings)
    llm = LLMGateway(settings, store)
    players = PlayerService(store)
    recommender = Recommender()
    generator = PuzzleGenerator(settings, store, llm)
    sessions = SessionService(settings, store, players, recommender, generator, llm)
    analytics = AnalyticsService(store, llm)
    runs = RunService(settings, store)
    nightgen = NightgenService(settings, store, llm, runs)
    runs.set_nightgen(nightgen)
    return Container(
        settings=settings,
        store=store,
        auth=ApiKeyService(store, env=settings.env),
        limiter=RateLimiter(settings.rate_limit_per_minute),
        llm=llm,
        generator=generator,
        players=players,
        recommender=recommender,
        sessions=sessions,
        analytics=analytics,
        runs=runs,
        nightgen=nightgen,
        sandbox=SandboxService(settings, store, llm),
    )
