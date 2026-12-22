"""Puzzle-bank browsing and player-level draw endpoints."""

from __future__ import annotations

from typing import Any

from fastapi import APIRouter, Depends, Query

from ..container import Container
from ..deps import get_container, require
from ..errors import NotFound, ValidationFailed
from ..puzzle_bank import VALID_MECHANISM_TYPES, PuzzleBank
from ..security import Principal

router = APIRouter(prefix="/v1/puzzle-bank", tags=["puzzle-bank"])


def _resolve_level(player_level: int | None, tier: int | None, difficulty: int | None) -> int | None:
    if player_level is not None and tier is not None and player_level != tier:
        raise ValidationFailed(
            "player_level and tier disagree",
            details={"player_level": player_level, "tier": tier},
        )
    resolved = difficulty if difficulty is not None else player_level if player_level is not None else tier
    if difficulty is not None and player_level is not None and difficulty != player_level:
        raise ValidationFailed(
            "difficulty and player_level disagree",
            details={"player_level": player_level, "difficulty": difficulty},
        )
    return resolved


def _excluded(raw: str | None) -> list[str]:
    return [item.strip() for item in (raw or "").split(",") if item.strip()]


def _check_room(bank: PuzzleBank, room: str | None) -> None:
    if room is not None and not bank.room_exists(room):
        raise NotFound(
            f"unknown puzzle-bank room: {room}",
            details={"room": room, "available": sorted(bank.rooms)},
        )


def _check_type(mechanism_type: str | None) -> None:
    if mechanism_type is not None and mechanism_type not in VALID_MECHANISM_TYPES:
        raise ValidationFailed(
            f"unknown mechanism_type: {mechanism_type}",
            details={"available": list(VALID_MECHANISM_TYPES)},
        )


@router.get("", summary="List the puzzle bank with optional tier/room filters")
def list_puzzles(
    player_level: int | None = Query(None, ge=1, le=6, description="Player level / tier (1-6)"),
    tier: int | None = Query(None, ge=1, le=6, description="Alias of player_level"),
    difficulty: int | None = Query(None, ge=1, le=6, description="Difficulty filter (alias of player_level)"),
    room: str | None = Query(None, description="Room background id, e.g. lighthouse_hall"),
    mechanism_type: str | None = Query(None, description="mirror_light / switch_sequence / symbol_lock / slider"),
    tag: str | None = Query(None, description="Optional tag filter"),
    container: Container = Depends(get_container),
    _: Principal = Depends(require("puzzle:read")),
) -> dict[str, Any]:
    bank = container.nightgen.puzzle_bank
    level = _resolve_level(player_level, tier, difficulty)
    _check_room(bank, room)
    _check_type(mechanism_type)
    puzzles = bank.filter(
        difficulty=level,
        room=room,
        mechanism_type=mechanism_type,
        tag=tag,
    )
    serialized = [bank.serialize(puzzle) for puzzle in puzzles]
    by_difficulty = {str(value): 0 for value in range(1, 7)}
    by_type = {value: 0 for value in VALID_MECHANISM_TYPES}
    for puzzle in serialized:
        by_difficulty[str(puzzle.get("difficulty"))] = by_difficulty.get(str(puzzle.get("difficulty")), 0) + 1
        by_type[str(puzzle.get("mechanism_type"))] = by_type.get(str(puzzle.get("mechanism_type")), 0) + 1
    return {
        "schema_version": bank.payload.get("schema_version"),
        "bank_id": bank.bank_id,
        "display_name": bank.payload.get("display_name"),
        "summary": bank.summary(),
        "validation_errors": bank.validate(),
        "filters": {
            "player_level": level,
            "room": room,
            "mechanism_type": mechanism_type,
            "tag": tag,
        },
        "returned": len(serialized),
        "counts_by_difficulty": by_difficulty,
        "counts_by_mechanism_type": by_type,
        "puzzles": serialized,
    }


@router.get("/draw", summary="Draw distinct puzzles matching the player's level")
def draw_puzzles(
    player_level: int | None = Query(None, ge=1, le=6),
    tier: int | None = Query(None, ge=1, le=6),
    count: int = Query(1, ge=1, le=4, description="How many distinct puzzles to draw"),
    room: str | None = Query(None),
    mechanism_type: str | None = Query(None),
    seed: str | None = Query(None, description="Deterministic seed; omit for a random draw"),
    exclude: str | None = Query(None, description="Comma-separated puzzle ids recently used"),
    diversify: bool = Query(True, description="Prefer different mechanism types within the draw"),
    fallback: bool = Query(True, description="Use nearest difficulty only if the exact tier cannot fill the request"),
    container: Container = Depends(get_container),
    _: Principal = Depends(require("puzzle:read")),
) -> dict[str, Any]:
    bank = container.nightgen.puzzle_bank
    level = _resolve_level(player_level, tier, None)
    if level is None:
        raise ValidationFailed("player_level (or tier) is required")
    _check_room(bank, room)
    _check_type(mechanism_type)
    result = bank.draw(
        player_level=level,
        room=room,
        mechanism_type=mechanism_type,
        count=count,
        exclude_ids=_excluded(exclude),
        seed=seed,
        diversify=diversify,
        fallback=fallback,
    )
    result["tier"] = level
    return result


@router.get(
    "/rooms/{room}/distribution",
    summary="Draw a room's puzzle distribution for a player level",
)
def room_distribution(
    room: str,
    player_level: int | None = Query(None, ge=1, le=6),
    tier: int | None = Query(None, ge=1, le=6),
    count: int | None = Query(None, ge=1, le=4),
    seed: str | None = Query(None),
    exclude: str | None = Query(None),
    fallback: bool = Query(True),
    container: Container = Depends(get_container),
    _: Principal = Depends(require("puzzle:read")),
) -> dict[str, Any]:
    bank = container.nightgen.puzzle_bank
    level = _resolve_level(player_level, tier, None)
    if level is None:
        raise ValidationFailed("player_level (or tier) is required")
    _check_room(bank, room)
    result = bank.room_distribution(
        room=room,
        player_level=level,
        count=count,
        exclude_ids=_excluded(exclude),
        seed=seed,
        fallback=fallback,
    )
    result["tier"] = level
    return result
