"""API key administration (requires the admin scope)."""

from __future__ import annotations

from fastapi import APIRouter, Depends, Query

from ..container import Container
from ..deps import get_container, require
from ..errors import NotFound
from ..schemas import (
    ApiKeyCreated,
    ApiKeyCreateRequest,
    ApiKeyPublic,
    NightScriptImportRequest,
    NightScriptImportResponse,
    NightScriptListResponse,
)
from ..security import Principal

router = APIRouter(prefix="/v1/admin", tags=["admin"])


@router.post("/keys", response_model=ApiKeyCreated, summary="Issue a new API key (plaintext shown once)")
def create_key(
    payload: ApiKeyCreateRequest,
    container: Container = Depends(get_container),
    _: Principal = Depends(require("admin")),
) -> ApiKeyCreated:
    raw, record = container.auth.issue(
        payload.name, scopes=payload.scopes, role=payload.role, expires_days=payload.expires_days
    )
    return ApiKeyCreated(
        api_key=raw,
        key=ApiKeyPublic(
            id=record["_id"],
            name=record["name"],
            role=record.get("role"),
            scopes=record["scopes"],
            created_at=record["created_at"],
            last_used_at=record.get("last_used_at"),
            expires_at=record.get("expires_at"),
            revoked=False,
        ),
    )


@router.get("/keys", response_model=list[ApiKeyPublic], summary="List keys (no secrets)")
def list_keys(
    container: Container = Depends(get_container),
    _: Principal = Depends(require("admin")),
) -> list[ApiKeyPublic]:
    return [
        ApiKeyPublic(
            id=doc["_id"],
            name=doc["name"],
            role=doc.get("role"),
            scopes=doc.get("scopes") or [],
            created_at=doc["created_at"],
            last_used_at=doc.get("last_used_at"),
            expires_at=doc.get("expires_at"),
            revoked=bool(doc.get("revoked")),
        )
        for doc in container.auth.list_keys()
    ]


@router.delete("/keys/{key_id}", status_code=204, summary="Revoke a key")
def revoke_key(
    key_id: str,
    container: Container = Depends(get_container),
    _: Principal = Depends(require("admin")),
) -> None:
    if not container.auth.revoke(key_id):
        raise NotFound(f"key {key_id} not found")


@router.post(
    "/night-scripts",
    response_model=NightScriptImportResponse,
    summary="Import/update SceneScript v1 night scripts (batch)",
)
def import_night_scripts(
    payload: NightScriptImportRequest,
    container: Container = Depends(get_container),
    _: Principal = Depends(require("admin")),
) -> NightScriptImportResponse:
    return container.runs.import_night_scripts(payload.scripts)


@router.get(
    "/night-scripts",
    response_model=NightScriptListResponse,
    summary="List imported night scripts (admin view includes answers)",
)
def list_night_scripts(
    tier: int | None = Query(default=None, ge=1, le=6),
    status: str | None = Query(default=None),
    container: Container = Depends(get_container),
    _: Principal = Depends(require("admin")),
) -> NightScriptListResponse:
    return container.runs.list_night_scripts(tier=tier, status=status)
