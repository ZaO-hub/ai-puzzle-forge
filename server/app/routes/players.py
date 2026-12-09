"""Player profile, recommendations and telemetry ingestion."""

from __future__ import annotations

from fastapi import APIRouter, Depends, Query

from ..container import Container
from ..deps import get_container, require
from ..schemas import (
    EventBatch,
    EventBatchResponse,
    PlayerProfile,
    Recommendation,
    RecommendationResponse,
)
from ..security import Principal
from ..serializers import to_public
from ..utils import truncate

router = APIRouter(prefix="/v1", tags=["players"])


@router.get(
    "/players/{player_id}/profile",
    response_model=PlayerProfile,
    summary="Skill rating, streak and preferences",
)
def profile(
    player_id: str,
    container: Container = Depends(get_container),
    _: Principal = Depends(require("profile:read")),
) -> PlayerProfile:
    return container.players.profile(player_id)


@router.get(
    "/players/{player_id}/recommendations",
    response_model=RecommendationResponse,
    summary="Explainable personalised puzzle recommendations",
)
def recommendations(
    player_id: str,
    limit: int = Query(default=5, ge=1, le=20),
    offset: int = Query(default=0, ge=-30, le=30, description="Difficulty offset in Elo points"),
    container: Container = Depends(get_container),
    _: Principal = Depends(require("profile:read")),
) -> RecommendationResponse:
    player = container.players.get_or_create(player_id)
    target = container.recommender.target_rating(float(player.get("rating", 1200)), offset)
    candidates = container.store.find("puzzles", {"status": "active"}, limit=300)
    ranked = container.recommender.score_candidates(
        player=player, candidates=candidates, target=target, limit=limit
    )
    return RecommendationResponse(
        player_id=player_id,
        target_rating=round(target, 1),
        items=[
            Recommendation(
                puzzle_id=item.puzzle["_id"],
                title=item.puzzle["title"],
                difficulty=int(item.puzzle["difficulty"]),
                rating=float(item.puzzle["rating"]),
                reason=truncate(item.reason, 120),
                score=item.score,
            )
            for item in ranked
        ],
    )


@router.post(
    "/events",
    response_model=EventBatchResponse,
    summary="Batch client telemetry (hint_viewed, level_abandoned, ...)",
)
def ingest_events(
    payload: EventBatch,
    container: Container = Depends(get_container),
    principal: Principal = Depends(require("telemetry:write")),
) -> EventBatchResponse:
    return container.analytics.ingest(payload, source=principal.name)
