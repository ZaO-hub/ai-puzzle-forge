"""Domain errors mapped to HTTP responses in ``app.main``."""

from __future__ import annotations


class AppError(Exception):
    status_code = 400
    code = "bad_request"

    def __init__(self, message: str, *, details: dict | None = None) -> None:
        super().__init__(message)
        self.message = message
        self.details = details or {}


class ValidationFailed(AppError):
    status_code = 422
    code = "validation_failed"


class Unauthorized(AppError):
    status_code = 401
    code = "unauthorized"


class Forbidden(AppError):
    status_code = 403
    code = "forbidden"


class NotFound(AppError):
    status_code = 404
    code = "not_found"


class Conflict(AppError):
    status_code = 409
    code = "conflict"


class RateLimited(AppError):
    status_code = 429
    code = "rate_limited"


class UpstreamUnavailable(AppError):
    status_code = 503
    code = "upstream_unavailable"


class SandboxDisabled(AppError):
    status_code = 403
    code = "sandbox_disabled"


class BudgetExceeded(AppError):
    status_code = 429
    code = "budget_exceeded"


class GenerationInvalid(AppError):
    status_code = 422
    code = "generation_invalid"
