"""Analytics endpoints (dashboard, per-puzzle quality, difficulty calibration)."""

from __future__ import annotations

from fastapi import APIRouter, Depends, Query

from ..container import Container
from ..deps import get_container, require
from ..schemas import (
    CalibrationResponse,
    OverviewResponse,
    PuzzleAnalyticsResponse,
    RunAnalyticsResponse,
)
from ..security import Principal

router = APIRouter(prefix="/v1/analytics", tags=["analytics"])


@router.get("/overview", response_model=OverviewResponse, summary="Funnel, solve rate and LLM cost")
def overview(
    days: int = Query(default=7, ge=1, le=90),
    container: Container = Depends(get_container),
    _: Principal = Depends(require("analytics:read")),
) -> OverviewResponse:
    return container.analytics.overview(days=days)


@router.get(
    "/puzzles/{puzzle_id}",
    response_model=PuzzleAnalyticsResponse,
    summary="Per-puzzle expected vs observed solve rate",
)
def puzzle_analytics(
    puzzle_id: str,
    container: Container = Depends(get_container),
    _: Principal = Depends(require("analytics:read")),
) -> PuzzleAnalyticsResponse:
    return container.analytics.puzzle_report(puzzle_id)


@router.get(
    "/runs/{run_id}",
    response_model=RunAnalyticsResponse,
    summary="Single-run score/tier/lives curve",
)
def run_analytics(
    run_id: str,
    container: Container = Depends(get_container),
    _: Principal = Depends(require("analytics:read")),
) -> RunAnalyticsResponse:
    return container.runs.run_report(run_id)


@router.get(
    "/calibration",
    response_model=CalibrationResponse,
    summary="Puzzles whose measured difficulty drifted from the model",
)
def calibration(
    min_attempts: int = Query(default=3, ge=1, le=1000),
    limit: int = Query(default=20, ge=1, le=100),
    container: Container = Depends(get_container),
    _: Principal = Depends(require("analytics:read")),
) -> CalibrationResponse:
    return container.analytics.calibration(min_attempts=min_attempts, limit=limit)
