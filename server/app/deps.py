"""FastAPI dependencies: container access, authentication, scopes."""

from __future__ import annotations

from fastapi import Depends, Request

from .container import Container
from .errors import Forbidden
from .security import Principal, extract_key


def get_container(request: Request) -> Container:
    return request.app.state.container


def current_principal(
    request: Request, container: Container = Depends(get_container)
) -> Principal:
    raw = extract_key(dict(request.headers))
    principal = container.auth.authenticate(raw)
    container.limiter.check(principal.key_id)
    request.state.principal = principal
    return principal


def require(*scopes: str):
    def dependency(principal: Principal = Depends(current_principal)) -> Principal:
        if not principal.has(*scopes):
            raise Forbidden(
                "this API key lacks the required scope",
                details={"required": list(scopes), "granted": sorted(principal.scopes)},
            )
        return principal

    return dependency
