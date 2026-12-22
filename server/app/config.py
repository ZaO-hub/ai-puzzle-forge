"""Application configuration.

All settings come from environment variables (twelve-factor style). A ``.env``
file is loaded from the repository root and from ``server/.env`` if present.
"""

from __future__ import annotations

import os
from dataclasses import dataclass, field
from functools import lru_cache
from pathlib import Path

REPO_ROOT = Path(__file__).resolve().parents[2]
SERVER_DIR = Path(__file__).resolve().parents[1]


def _load_dotenv(path: Path) -> None:
    """Minimal .env loader (no external dependency, real env always wins)."""
    if not path.is_file():
        return
    for raw in path.read_text(encoding="utf-8").splitlines():
        line = raw.strip()
        if not line or line.startswith("#") or "=" not in line:
            continue
        key, value = line.split("=", 1)
        key, value = key.strip(), value.strip().strip('"').strip("'")
        if key:
            os.environ.setdefault(key, value)


for _candidate in (REPO_ROOT / ".env", SERVER_DIR / ".env"):
    _load_dotenv(_candidate)


def _str(name: str, default: str) -> str:
    return os.environ.get(name, default).strip()


def _int(name: str, default: int) -> int:
    try:
        return int(os.environ.get(name, str(default)))
    except ValueError:
        return default


def _float(name: str, default: float) -> float:
    try:
        return float(os.environ.get(name, str(default)))
    except ValueError:
        return default


def _bool(name: str, default: bool) -> bool:
    raw = os.environ.get(name)
    if raw is None:
        return default
    return raw.strip().lower() in {"1", "true", "yes", "on"}


def _csv(name: str, default: str) -> list[str]:
    return [item.strip() for item in os.environ.get(name, default).split(",") if item.strip()]


@dataclass(frozen=True)
class Settings:
    app_name: str = "PuzzleForge API"
    version: str = "1.0.0"
    env: str = "dev"

    host: str = "127.0.0.1"
    port: int = 8077
    log_level: str = "INFO"
    cors_origins: list[str] = field(default_factory=lambda: ["*"])

    # storage: "memory" (zero-dependency demo) or "mongo" (production)
    storage: str = "memory"
    mongodb_uri: str = "mongodb://localhost:27017"
    mongodb_db: str = "puzzleforge"
    mongodb_timeout_ms: int = 3000

    # LLM: "auto" prefers DeepSeek when its key exists, then OpenAI, else the offline forge
    llm_provider: str = "auto"
    openai_api_key: str = ""
    openai_base_url: str = "https://api.openai.com/v1"
    openai_model: str = "gpt-4o"
    deepseek_api_key: str = ""
    deepseek_base_url: str = "https://api.deepseek.com"
    deepseek_model: str = "deepseek-flash"
    openai_timeout_seconds: float = 45.0
    # DeepSeek reasoning models: "none" disables thinking (fast, cheap, no hidden
    # reasoning tokens); "low"/"medium"/"high" enable it progressively.
    llm_reasoning_effort: str = "none"
    llm_max_retries: int = 2
    llm_input_usd_per_mtok: float = 2.5
    llm_output_usd_per_mtok: float = 10.0

    rate_limit_per_minute: int = 600
    request_body_limit_kb: int = 256
    seed_demo_key: bool = False
    seed_puzzles: int = 0
    # Generate a fresh night script for each run day from the templates instead
    # of only selecting a pre-generated script.
    generate_daily_scripts: bool = True
    # Optional fixed development keys so restarts do not invalidate the Unity
    # client's ApiConfig. Never set these in production.
    demo_admin_key: str = ""
    demo_unity_key: str = ""

    # M6 realtime generation sandbox (default off; isolated from the main run loop).
    sandbox_enabled: bool = False
    sandbox_model: str = "deepseek-flash"
    sandbox_reasoning_effort: str = "none"
    sandbox_max_tokens: int = 2500
    sandbox_timeout_seconds: float = 30.0
    sandbox_max_calls_per_day: int = 50
    sandbox_daily_budget_usd: float = 0.5
    sandbox_rate_limit_per_minute: int = 5
    sandbox_collection: str = "sandbox_scripts"

    data_dir: Path = REPO_ROOT / "data"

    @property
    def resolved_provider(self) -> str:
        provider = (self.llm_provider or "auto").lower()
        if provider == "local":
            return "local"
        if provider == "openai":
            return "openai"
        if provider == "deepseek":
            return "deepseek"
        if self.deepseek_api_key:
            return "deepseek"
        if self.openai_api_key:
            return "openai"
        return "local"

    @property
    def resolved_api_key(self) -> str:
        return self.deepseek_api_key if self.resolved_provider == "deepseek" else self.openai_api_key

    @property
    def resolved_base_url(self) -> str:
        return self.deepseek_base_url if self.resolved_provider == "deepseek" else self.openai_base_url

    @property
    def resolved_model(self) -> str:
        provider = self.resolved_provider
        if provider == "deepseek":
            return self.deepseek_model
        if provider == "openai":
            return self.openai_model
        return ""

    @property
    def llm_enabled(self) -> bool:
        return self.resolved_provider != "local" and bool(self.resolved_api_key)

    @property
    def llm_mode(self) -> str:
        return self.resolved_model if self.llm_enabled else "offline-forge"

    @classmethod
    def from_env(cls) -> "Settings":
        data_dir = Path(_str("PUZZLEFORGE_DATA_DIR", str(REPO_ROOT / "data")))
        return cls(
            app_name=_str("PUZZLEFORGE_APP_NAME", "PuzzleForge API"),
            version=_str("PUZZLEFORGE_VERSION", "1.0.0"),
            env=_str("PUZZLEFORGE_ENV", "dev"),
            host=_str("PUZZLEFORGE_HOST", "127.0.0.1"),
            port=_int("PUZZLEFORGE_PORT", 8077),
            log_level=_str("PUZZLEFORGE_LOG_LEVEL", "INFO").upper(),
            cors_origins=_csv("PUZZLEFORGE_CORS_ORIGINS", "*"),
            storage=_str("PUZZLEFORGE_STORAGE", "memory").lower(),
            mongodb_uri=_str("PUZZLEFORGE_MONGODB_URI", "mongodb://localhost:27017"),
            mongodb_db=_str("PUZZLEFORGE_MONGODB_DB", "puzzleforge"),
            mongodb_timeout_ms=_int("PUZZLEFORGE_MONGODB_TIMEOUT_MS", 3000),
            llm_provider=_str("PUZZLEFORGE_LLM_PROVIDER", "auto").lower(),
            openai_api_key=_str("OPENAI_API_KEY", ""),
            openai_base_url=_str("OPENAI_BASE_URL", "https://api.openai.com/v1"),
            openai_model=_str("OPENAI_MODEL", "gpt-4o"),
            deepseek_api_key=_str("DEEPSEEK_API_KEY", ""),
            deepseek_base_url=_str("DEEPSEEK_BASE_URL", "https://api.deepseek.com"),
            deepseek_model=_str("DEEPSEEK_MODEL", "deepseek-flash"),
            llm_reasoning_effort=_str("PUZZLEFORGE_LLM_REASONING_EFFORT", "none").lower(),
            openai_timeout_seconds=_float("OPENAI_TIMEOUT_SECONDS", 45.0),
            llm_max_retries=_int("PUZZLEFORGE_LLM_MAX_RETRIES", 2),
            llm_input_usd_per_mtok=_float("PUZZLEFORGE_LLM_INPUT_USD_PER_MTOK", 2.5),
            llm_output_usd_per_mtok=_float("PUZZLEFORGE_LLM_OUTPUT_USD_PER_MTOK", 10.0),
            rate_limit_per_minute=_int("PUZZLEFORGE_RATE_LIMIT_PER_MINUTE", 600),
            request_body_limit_kb=_int("PUZZLEFORGE_BODY_LIMIT_KB", 256),
            seed_demo_key=_bool("PUZZLEFORGE_SEED_DEMO_KEY", False),
            seed_puzzles=_int("PUZZLEFORGE_SEED_PUZZLES", 0),
            generate_daily_scripts=_bool("PUZZLEFORGE_GENERATE_DAILY_SCRIPTS", True),
            demo_admin_key=_str("PUZZLEFORGE_DEMO_ADMIN_KEY", ""),
            demo_unity_key=_str("PUZZLEFORGE_DEMO_UNITY_KEY", ""),
            sandbox_enabled=_bool("PUZZLEFORGE_SANDBOX_ENABLED", False),
            sandbox_model=_str("SANDBOX_MODEL", "deepseek-flash"),
            sandbox_reasoning_effort=_str("SANDBOX_REASONING_EFFORT", "none").lower(),
            sandbox_max_tokens=_int("SANDBOX_MAX_TOKENS", 2500),
            sandbox_timeout_seconds=_float("SANDBOX_TIMEOUT_SECONDS", 30.0),
            sandbox_max_calls_per_day=_int("SANDBOX_MAX_CALLS_PER_DAY", 50),
            sandbox_daily_budget_usd=_float("SANDBOX_DAILY_BUDGET_USD", 0.5),
            sandbox_rate_limit_per_minute=_int("SANDBOX_RATE_LIMIT_PER_MINUTE", 5),
            sandbox_collection=_str("SANDBOX_COLLECTION", "sandbox_scripts"),
            data_dir=data_dir,
        )


@lru_cache(maxsize=1)
def get_settings() -> Settings:
    return Settings.from_env()


def reset_settings_cache() -> None:
    """Used by tests to rebuild settings after patching the environment."""
    get_settings.cache_clear()
