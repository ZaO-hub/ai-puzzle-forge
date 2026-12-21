"""M6 realtime generation sandbox endpoint (admin / sandbox key only)."""

from __future__ import annotations

from fastapi import APIRouter, Depends

from ..container import Container
from ..deps import get_container, require
from ..schemas import SandboxGenerateRequest, SandboxGenerateResponse
from ..security import Principal

router = APIRouter(prefix="/v1/sandbox", tags=["sandbox"])


@router.post(
    "/generate",
    response_model=SandboxGenerateResponse,
    summary="Generate and validate a free-form SceneScript in the isolated sandbox",
)
def generate(
    payload: SandboxGenerateRequest,
    container: Container = Depends(get_container),
    principal: Principal = Depends(require("admin")),
) -> SandboxGenerateResponse:
    return container.sandbox.generate(payload, key_id=principal.key_id)
