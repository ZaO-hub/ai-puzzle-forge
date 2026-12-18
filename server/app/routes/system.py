"""Unauthenticated system endpoints."""

from __future__ import annotations

import time

from fastapi import APIRouter, Depends, Request

from ..config import Settings
from ..container import Container
from ..deps import get_container
from ..generator import LOCALES, THEME_NAMES
from ..schemas import HealthResponse, MetaResponse
from ..security import ALL_SCOPES

router = APIRouter(prefix="/v1", tags=["system"])


@router.get("/health", response_model=HealthResponse, summary="Liveness and dependency probe")
def health(request: Request, container: Container = Depends(get_container)) -> HealthResponse:
    settings: Settings = container.settings
    storage_ok = container.store.ping()
    started = getattr(request.app.state, "started_at", time.monotonic())
    return HealthResponse(
        status="ok" if storage_ok else "degraded",
        version=settings.version,
        storage=container.store.backend,
        storage_ok=storage_ok,
        llm_mode=container.llm.mode,
        uptime_seconds=round(time.monotonic() - started, 1),
    )


@router.get("/meta", response_model=MetaResponse, summary="Static capability catalogue")
def meta(request: Request, container: Container = Depends(get_container)) -> MetaResponse:
    settings = container.settings
    return MetaResponse(
        app=settings.app_name,
        version=settings.version,
        env=settings.env,
        storage=container.store.backend,
        llm_mode=container.llm.mode,
        puzzle_types=[
            "pattern",
            "observation",
            "combination",
            "cipher",
            "logic_order",
            "riddle",
            "wordplay",
            "sequence",
        ],
        locales=LOCALES,
        themes=THEME_NAMES,
        scopes=list(ALL_SCOPES),
        rate_limit_per_minute=settings.rate_limit_per_minute,
        docs_url=str(request.base_url).rstrip("/") + "/docs",
    )
