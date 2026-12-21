"""Run loop endpoints (M3)."""

from __future__ import annotations

from fastapi import APIRouter, Depends

from ..container import Container
from ..deps import get_container, require
from ..schemas import (
    DayCompleteRequest,
    DayCompleteResponse,
    DayPayloadResponse,
    RunCreateRequest,
    RunStateResponse,
)
from ..security import Principal

router = APIRouter(prefix="/v1/runs", tags=["runs"])


@router.post(
    "",
    response_model=RunStateResponse,
    status_code=201,
    summary="Create a run (or return the player's active run)",
)
def create_run(
    payload: RunCreateRequest,
    container: Container = Depends(get_container),
    _: Principal = Depends(require("session:write")),
) -> RunStateResponse:
    return container.runs.create_run(payload.player_id)


@router.get("/{run_id}", response_model=RunStateResponse, summary="Resume a run")
def get_run(
    run_id: str,
    container: Container = Depends(get_container),
    _: Principal = Depends(require("session:write")),
) -> RunStateResponse:
    return container.runs.get_run(run_id)


@router.get(
    "/{run_id}/days/{day}",
    response_model=DayPayloadResponse,
    summary="Get the SceneScript payload for the current day",
)
def get_day(
    run_id: str,
    day: int,
    container: Container = Depends(get_container),
    _: Principal = Depends(require("session:write")),
) -> DayPayloadResponse:
    return container.runs.get_day(run_id, day)


@router.post(
    "/{run_id}/days/{day}/complete",
    response_model=DayCompleteResponse,
    summary="Settle a day (idempotent per run/day)",
)
def complete_day(
    run_id: str,
    day: int,
    payload: DayCompleteRequest,
    container: Container = Depends(get_container),
    _: Principal = Depends(require("session:write")),
) -> DayCompleteResponse:
    return container.runs.complete_day(run_id, day, payload)
