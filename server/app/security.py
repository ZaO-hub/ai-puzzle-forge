"""API-key authentication and rate limiting.

Keys are never stored in clear text: the service keeps a lookup prefix plus a
salted SHA-256 digest. Keys look like ``pf_dev_<24 url-safe chars>``.
"""

from __future__ import annotations

import hashlib
import hmac
import secrets
import threading
import time
from collections import deque
from dataclasses import dataclass
from datetime import datetime, timedelta, timezone
from typing import Any, Iterable

from .errors import RateLimited, Unauthorized
from .storage import Store
from .utils import new_id, utcnow

ALL_SCOPES: tuple[str, ...] = (
    "puzzle:read",
    "puzzle:write",
    "puzzle:admin",
    "session:write",
    "profile:read",
    "telemetry:write",
    "analytics:read",
    "admin",
)

ROLE_PRESETS: dict[str, tuple[str, ...]] = {
    "unity-client": ("puzzle:read", "session:write", "profile:read", "telemetry:write"),
    "content-designer": ("puzzle:read", "puzzle:write", "analytics:read"),
    "analyst": ("analytics:read",),
    "admin": ALL_SCOPES,
}


@dataclass(frozen=True)
class Principal:
    key_id: str
    name: str
    scopes: frozenset[str]

    def has(self, *scopes: str) -> bool:
        return set(scopes).issubset(self.scopes) or "admin" in self.scopes


def hash_key(raw: str, salt: str) -> str:
    return hashlib.sha256((salt + raw).encode("utf-8")).hexdigest()


def _lookup_of(raw: str) -> str:
    return raw[:20]


class ApiKeyService:
    COLLECTION = "api_keys"

    def __init__(self, store: Store, env: str = "dev") -> None:
        self._store = store
        self._env = env
        self._cache: dict[str, Principal] = {}
        self._lock = threading.RLock()

    # ------------------------------------------------------------------ issue
    def issue(
        self,
        name: str,
        *,
        scopes: Iterable[str] | None = None,
        role: str | None = None,
        expires_days: int | None = None,
        raw: str | None = None,
    ) -> tuple[str, dict[str, Any]]:
        name = (name or "").strip()
        if not name:
            raise ValueError("name is required")
        if role:
            if role not in ROLE_PRESETS:
                raise ValueError(f"unknown role: {role}")
            resolved = set(ROLE_PRESETS[role])
        else:
            resolved = set(scopes or ())
        unknown = resolved - set(ALL_SCOPES)
        if unknown:
            raise ValueError(f"unknown scopes: {sorted(unknown)}")
        if not resolved:
            raise ValueError("at least one scope is required")

        raw = (raw or "").strip() or f"pf_{self._env}_{secrets.token_urlsafe(24)}"
        salt = secrets.token_hex(16)
        record = {
            "_id": new_id("key"),
            "name": name,
            "lookup": _lookup_of(raw),
            "salt": salt,
            "hash": hash_key(raw, salt),
            "scopes": sorted(resolved),
            "role": role,
            "created_at": utcnow(),
            "last_used_at": None,
            "expires_at": utcnow() + timedelta(days=expires_days) if expires_days else None,
            "revoked": False,
        }
        self._store.insert(self.COLLECTION, record)
        public = {k: v for k, v in record.items() if k not in {"salt", "hash", "lookup"}}
        return raw, public

    # ------------------------------------------------------------------ auth
    def authenticate(self, raw: str | None) -> Principal:
        if not raw:
            raise Unauthorized("missing API key (send X-API-Key header)")
        if len(raw) > 200:
            raise Unauthorized("invalid API key")
        with self._lock:
            cached = self._cache.get(raw)
            if cached is not None:
                return cached
        record = self._store.find(self.COLLECTION, {"lookup": _lookup_of(raw)})
        if not record:
            raise Unauthorized("invalid API key")
        doc = record[0]
        if doc.get("revoked"):
            raise Unauthorized("API key revoked")
        expires_at = doc.get("expires_at")
        if expires_at and _as_utc(expires_at) <= utcnow():
            raise Unauthorized("API key expired")
        if not hmac.compare_digest(hash_key(raw, doc["salt"]), doc["hash"]):
            raise Unauthorized("invalid API key")
        principal = Principal(
            key_id=doc["_id"],
            name=doc["name"],
            scopes=frozenset(doc.get("scopes", ())),
        )
        with self._lock:
            self._cache[raw] = principal
        self._store.update(self.COLLECTION, doc["_id"], {"last_used_at": utcnow()})
        return principal

    def list_keys(self) -> list[dict[str, Any]]:
        docs = self._store.find(self.COLLECTION, sort=("created_at", -1))
        return [{k: v for k, v in d.items() if k not in {"salt", "hash", "lookup"}} for d in docs]

    def revoke(self, key_id: str) -> bool:
        doc = self._store.get(self.COLLECTION, key_id)
        if not doc:
            return False
        self._store.update(self.COLLECTION, key_id, {"revoked": True, "revoked_at": utcnow()})
        with self._lock:
            self._cache = {k: v for k, v in self._cache.items() if v.key_id != key_id}
        return True

    def ensure_seed_key(self, name: str = "dev-console", role: str = "admin") -> tuple[str, dict] | None:
        """Create a well-known development key exactly once (opt-in)."""
        existing = self._store.find(self.COLLECTION, {"name": name})
        if existing:
            return None
        return self.issue(name, role=role)


def _as_utc(value: datetime) -> datetime:
    return value if value.tzinfo else value.replace(tzinfo=timezone.utc)


def extract_key(headers: dict[str, str]) -> str | None:
    api_key = headers.get("x-api-key")
    if api_key:
        return api_key.strip()
    auth = headers.get("authorization", "")
    if auth.lower().startswith("bearer "):
        return auth[7:].strip()
    return None


class RateLimiter:
    """Sliding-window limiter, one deque per API key (process-local)."""

    def __init__(self, limit_per_minute: int, window_seconds: float = 60.0) -> None:
        self.limit = max(1, int(limit_per_minute))
        self.window = window_seconds
        self._hits: dict[str, deque[float]] = {}
        self._lock = threading.Lock()

    def check(self, identity: str) -> tuple[int, int]:
        now = time.monotonic()
        cutoff = now - self.window
        with self._lock:
            bucket = self._hits.setdefault(identity, deque())
            while bucket and bucket[0] < cutoff:
                bucket.popleft()
            if len(bucket) >= self.limit:
                retry_after = max(1, int(self.window - (now - bucket[0])) + 1)
                raise RateLimited(
                    f"rate limit exceeded ({self.limit}/min)",
                    details={"retry_after_seconds": retry_after},
                )
            bucket.append(now)
            return len(bucket), self.limit
