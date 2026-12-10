"""Gameplay session endpoints."""

from __future__ import annotations

from fastapi import APIRouter, Depends, Query

from ..container import Container
from ..deps import get_container, require
from ..schemas import (
    AnswerSubmission,
    AttemptResult,
    HintRequest,
    HintResponse,
    SessionCreateRequest,
    SessionPublic,
)
from ..security import Principal
from ..serializers import to_session

router = APIRouter(prefix="/v1/sessions", tags=["sessions"])


@router.get("/daily", response_model=SessionPublic, summary="Deterministic daily challenge")
def daily(
    player_id: str = Query(..., min_length=1, max_length=64),
    size: int = Query(default=5, ge=1, le=10),
    container: Container = Depends(get_container),
    _: Principal = Depends(require("session:write")),
) -> SessionPublic:
    session, puzzles = container.sessions.start_daily(player_id, size)
    return to_session(session, puzzles)


@router.post("", response_model=SessionPublic, summary="Start a personalised level set")
def start_session(
    payload: SessionCreateRequest,
    container: Container = Depends(get_container),
    _: Principal = Depends(require("session:write")),
) -> SessionPublic:
    session, puzzles = container.sessions.start(payload)
    return to_session(session, puzzles)


@router.get("/{session_id}", response_model=SessionPublic, summary="Resume a session")
def get_session(
    session_id: str,
    container: Container = Depends(get_container),
    _: Principal = Depends(require("session:write")),
) -> SessionPublic:
    session, puzzles = container.sessions.get(session_id)
    return to_session(session, puzzles)


@router.post(
    "/{session_id}/attempts",
    response_model=AttemptResult,
    summary="Submit an answer and receive rating, score and next puzzle",
)
def submit_attempt(
    session_id: str,
    payload: AnswerSubmission,
    container: Container = Depends(get_container),
    _: Principal = Depends(require("session:write")),
) -> AttemptResult:
    return container.sessions.submit(session_id, payload)


@router.post(
    "/{session_id}/hints",
    response_model=HintResponse,
    summary="Unlock the next hint level (costs score)",
)
def request_hint(
    session_id: str,
    payload: HintRequest,
    container: Container = Depends(get_container),
    _: Principal = Depends(require("session:write")),
) -> HintResponse:
    return container.sessions.request_hint(session_id, payload)
