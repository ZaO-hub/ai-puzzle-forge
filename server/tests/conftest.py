import json
import os
import sys
from pathlib import Path

import pytest

SERVER_DIR = Path(__file__).resolve().parents[1]
sys.path.insert(0, str(SERVER_DIR))

os.environ.setdefault("PUZZLEFORGE_STORAGE", "memory")
os.environ.setdefault("PUZZLEFORGE_SEED_DEMO_KEY", "false")

from fastapi.testclient import TestClient  # noqa: E402

from app.config import Settings  # noqa: E402
from app.main import create_app  # noqa: E402


@pytest.fixture()
def settings(tmp_path: Path) -> Settings:
    return Settings(
        env="test",
        storage="memory",
        seed_demo_key=True,
        data_dir=tmp_path,
        rate_limit_per_minute=10000,
        llm_provider="local",
        generate_daily_scripts=False,
    )


@pytest.fixture()
def client(settings: Settings):
    app = create_app(settings)
    with TestClient(app) as test_client:
        yield test_client


@pytest.fixture()
def keys(settings: Settings) -> dict[str, str]:
    path = settings.data_dir / "issued_keys.json"
    return json.loads(path.read_text(encoding="utf-8"))


@pytest.fixture()
def admin_headers(keys) -> dict[str, str]:
    return {"X-API-Key": keys["dev-console"]}


@pytest.fixture()
def unity_headers(keys) -> dict[str, str]:
    return {"X-API-Key": keys["unity-client"]}
