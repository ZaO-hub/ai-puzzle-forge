"""Puzzle content endpoints: generation, browsing, reveal, quality rating."""

from __future__ import annotations

from typing import Union

from fastapi import APIRouter, Depends, Query

from ..container import Container
from ..deps import get_container, require
from ..errors import Forbidden, NotFound
from ..schemas import (
    PuzzleGenerateRequest,
    PuzzleListResponse,
    PuzzlePrivate,
    PuzzlePublic,
    PuzzleRateRequest,
    PuzzleStats,
    RevealResponse,
)
from ..security import Principal
from ..serializers import puzzle_stats, to_private, to_public
from ..utils import new_id, utcnow

router = APIRouter(prefix="/v1/puzzles", tags=["puzzles"])


@router.post(
    "/generate",
    response_model=Union[PuzzlePrivate, PuzzlePublic],
    summary="Generate one puzzle with GPT-4 (falls back to the offline forge)",
)
def generate(
    payload: PuzzleGenerateRequest,
    container: Container = Depends(get_container),
    principal: Principal = Depends(require("puzzle:write")),
) -> PuzzlePrivate | PuzzlePublic:
    if payload.include_solution and not principal.has("puzzle:admin"):
        raise Forbidden("include_solution requires the puzzle:admin scope")
    outcome = container.generator.generate(payload)
    doc = outcome.doc
    if payload.include_solution:
        return to_private(doc)
    return to_public(doc)


@router.get("", response_model=PuzzleListResponse, summary="Browse the puzzle catalogue")
def list_puzzles(
    puzzle_type: str | None = Query(default=None, alias="type"),
    difficulty_min: int = Query(default=1, ge=1, le=100),
    difficulty_max: int = Query(default=100, ge=1, le=100),
    tag: str | None = None,
    q: str | None = Query(default=None, max_length=40, description="Title substring search"),
    limit: int = Query(default=20, ge=1, le=50),
    offset: int = Query(default=0, ge=0),
    container: Container = Depends(get_container),
    _: Principal = Depends(require("puzzle:read")),
) -> PuzzleListResponse:
    docs = container.store.find("puzzles", {"status": "active"})
    filtered = [
        d
        for d in docs
        if difficulty_min <= int(d.get("difficulty", 0)) <= difficulty_max
        and (not puzzle_type or d.get("type") == puzzle_type)
        and (not tag or tag in (d.get("tags") or []))
        and (not q or q.lower() in str(d.get("title", "")).lower())
    ]
    filtered.sort(key=lambda d: d.get("created_at"), reverse=True)
    page = filtered[offset : offset + limit]
    return PuzzleListResponse(
        items=[to_public(d) for d in page], total=len(filtered), limit=limit, offset=offset
    )


@router.get("/{puzzle_id}", response_model=PuzzlePublic, summary="Fetch one puzzle (answer hidden)")
def get_puzzle(
    puzzle_id: str,
    container: Container = Depends(get_container),
    _: Principal = Depends(require("puzzle:read")),
) -> PuzzlePublic:
    doc = container.store.get("puzzles", puzzle_id)
    if not doc:
        raise NotFound(f"puzzle {puzzle_id} not found")
    return to_public(doc)


@router.post(
    "/{puzzle_id}/reveal",
    response_model=RevealResponse,
    summary="Reveal the answer (audited, requires puzzle:admin)",
)
def reveal(
    puzzle_id: str,
    container: Container = Depends(get_container),
    principal: Principal = Depends(require("puzzle:admin")),
) -> RevealResponse:
    doc = container.store.get("puzzles", puzzle_id)
    if not doc:
        raise NotFound(f"puzzle {puzzle_id} not found")
    container.store.insert(
        "audit_log",
        {
            "_id": new_id("audit"),
            "action": "puzzle.reveal",
            "puzzle_id": puzzle_id,
            "actor": principal.name,
            "key_id": principal.key_id,
            "created_at": utcnow(),
        },
    )
    return RevealResponse(
        puzzle_id=puzzle_id,
        answer=doc.get("answer", ""),
        answer_aliases=list(doc.get("answer_aliases") or []),
        solution_steps=list(doc.get("solution_steps") or []),
    )


@router.post("/{puzzle_id}/rate", response_model=PuzzleStats, summary="Rate puzzle quality (1-5)")
def rate(
    puzzle_id: str,
    payload: PuzzleRateRequest,
    container: Container = Depends(get_container),
    principal: Principal = Depends(require("session:write")),
) -> PuzzleStats:
    doc = container.store.get("puzzles", puzzle_id)
    if not doc:
        raise NotFound(f"puzzle {puzzle_id} not found")
    container.store.insert(
        "ratings",
        {
            "_id": new_id("rt"),
            "puzzle_id": puzzle_id,
            "score": payload.score,
            "comment": payload.comment,
            "key_id": principal.key_id,
            "created_at": utcnow(),
        },
    )
    stats = dict(doc.get("stats") or {})
    stats["quality_sum"] = float(stats.get("quality_sum", 0.0)) + payload.score
    stats["quality_count"] = int(stats.get("quality_count", 0)) + 1
    updated = container.store.update("puzzles", puzzle_id, {"stats": stats})
    return puzzle_stats(updated or doc)
