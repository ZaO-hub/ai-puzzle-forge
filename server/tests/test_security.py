import pytest

from app.errors import RateLimited, Unauthorized
from app.security import ApiKeyService, RateLimiter, hash_key
from app.storage import MemoryStore


def test_issue_and_authenticate():
    service = ApiKeyService(MemoryStore(), env="test")
    raw, record = service.issue("unity", role="unity-client")

    assert raw.startswith("pf_test_")
    assert "hash" not in record and "salt" not in record
    assert record["scopes"] == ["profile:read", "puzzle:read", "session:write", "telemetry:write"]

    principal = service.authenticate(raw)
    assert principal.name == "unity"
    assert principal.has("session:write")
    assert not principal.has("puzzle:write")


def test_keys_are_not_stored_in_clear_text():
    store = MemoryStore()
    service = ApiKeyService(store, env="test")
    raw, _ = service.issue("analyst", role="analyst")
    stored = store.get("api_keys", store.find("api_keys")[0]["_id"])
    assert raw not in str(stored)
    assert stored["hash"] == hash_key(raw, stored["salt"])


@pytest.mark.parametrize("bad", [None, "", "pf_test_wrong", "x" * 500])
def test_rejects_bad_keys(bad):
    service = ApiKeyService(MemoryStore(), env="test")
    service.issue("admin-key", role="admin")
    with pytest.raises(Unauthorized):
        service.authenticate(bad)


def test_revoked_key_is_rejected():
    service = ApiKeyService(MemoryStore(), env="test")
    raw, record = service.issue("temp", role="analyst")
    assert service.revoke(record["_id"]) is True
    with pytest.raises(Unauthorized):
        service.authenticate(raw)


def test_admin_scope_implies_everything():
    service = ApiKeyService(MemoryStore(), env="test")
    raw, _ = service.issue("root", role="admin")
    principal = service.authenticate(raw)
    assert principal.has("puzzle:write", "analytics:read", "session:write")


def test_rate_limiter_sliding_window():
    limiter = RateLimiter(limit_per_minute=2)
    limiter.check("k")
    limiter.check("k")
    with pytest.raises(RateLimited):
        limiter.check("k")
    # other identities are unaffected
    limiter.check("other")
