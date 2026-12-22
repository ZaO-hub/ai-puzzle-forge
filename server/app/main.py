"""FastAPI application factory."""

from __future__ import annotations

import json
import logging
import os
import threading
import time
import uuid
from contextlib import asynccontextmanager

from fastapi import FastAPI, Request
from fastapi.exceptions import RequestValidationError
from fastapi.middleware.cors import CORSMiddleware
from fastapi.responses import JSONResponse

from .config import Settings, get_settings
from .container import Container, build_container
from .errors import AppError, RateLimited
from .routes import admin, analytics, players, puzzle_bank, puzzles, runs, sandbox, sessions, system

log = logging.getLogger("puzzleforge")

DESCRIPTION = """
**谜境工坊 / PuzzleForge** —— AI 驱动的智能解谜游戏生成系统后端。

* **LLM 内容生成（DeepSeek 默认，兼容 GPT-4）**：谜题正文、分级提示、解题解析、错误反馈全部由 LLM 产出，JSON Schema 强校验，失败自动降级到离线生成器。
* **难度自适应**：Elo 潜变量模型同时给玩家与谜题打分，按 70% 目标成功率选题，谜题难度随真实数据自校准。
* **MongoDB 内容库**：支持多实例部署，所有统计与实验数据同库落盘。
* **可解释推荐**：难度拟合 + 题材偏好 + 新鲜度 + 质量的加权评分，每个推荐都返回理由。
* **实时分析**：解题率、提示率、LLM 成本与延迟、难度漂移一览。

## 鉴权

所有业务接口都需要 API Key，放在 `X-API-Key` 请求头（也接受 `Authorization: Bearer <key>`）。
Key 由管理员通过 `POST /v1/admin/keys` 签发，权限按 scope 收敛：`puzzle:read`、`puzzle:write`、
`puzzle:admin`、`session:write`、`profile:read`、`telemetry:write`、`analytics:read`、`admin`。

点击右上角 **Authorize** 填入你的 Key 即可在本文档中直接调试。
"""


def configure_logging(settings: Settings) -> None:
    logging.basicConfig(
        level=getattr(logging, settings.log_level, logging.INFO),
        format="%(asctime)s %(levelname)-7s %(name)s | %(message)s",
        datefmt="%H:%M:%S",
        force=True,
    )


def seed_demo_keys(container: Container) -> None:
    """Create the opt-in development keys and persist them outside the repo."""
    settings = container.settings
    if not settings.seed_demo_key:
        return
    issued: dict[str, str] = {}
    for name, role, fixed in (
        ("dev-console", "admin", settings.demo_admin_key),
        ("unity-client", "unity-client", settings.demo_unity_key),
    ):
        if container.store.find("api_keys", {"name": name}, limit=1):
            continue
        raw, _record = container.auth.issue(name, role=role, raw=fixed or None)
        issued[name] = raw

    if not issued:
        return
    settings.data_dir.mkdir(parents=True, exist_ok=True)
    target = settings.data_dir / "issued_keys.json"
    existing: dict[str, str] = {}
    if target.is_file():
        try:
            existing = json.loads(target.read_text(encoding="utf-8"))
        except json.JSONDecodeError:
            existing = {}
    existing.update(issued)
    target.write_text(json.dumps(existing, ensure_ascii=False, indent=2), encoding="utf-8")
    try:
        os.chmod(target, 0o600)
    except OSError:  # pragma: no cover - Windows
        pass
    log.warning("development API keys written to %s (plaintext, never commit this file)", target)


def _safe_seed(container: Container, count: int) -> None:
    """Run the demo seeding in a background thread; never crash the process."""
    from .seed import seed_puzzles

    try:
        seed_puzzles(container, count=count)
        log.info("background seeding finished (%s puzzles requested)", count)
    except Exception:  # pragma: no cover - depends on upstream LLM
        log.exception("background seeding failed")


def create_app(settings: Settings | None = None) -> FastAPI:
    settings = settings or get_settings()
    configure_logging(settings)
    settings.data_dir.mkdir(parents=True, exist_ok=True)
    container = build_container(settings)

    @asynccontextmanager
    async def lifespan(app: FastAPI):
        seed_demo_keys(container)
        container.runs.ensure_default_endings()
        if settings.seed_puzzles and container.store.count("puzzles") == 0:
            from .seed import seed_puzzles

            # Seeding with a live LLM can take tens of seconds, so it must not
            # block startup: the API starts serving immediately and the seed
            # runs in a daemon thread.
            threading.Thread(
                target=_safe_seed,
                args=(container, settings.seed_puzzles),
                name="puzzleforge-seed",
                daemon=True,
            ).start()
        log.info(
            "PuzzleForge %s starting (env=%s storage=%s llm=%s)",
            settings.version,
            settings.env,
            container.store.backend,
            container.llm.mode,
        )
        yield
        container.store.close()

    app = FastAPI(
        title="谜境工坊 PuzzleForge API",
        version=settings.version,
        description=DESCRIPTION,
        docs_url="/docs",
        redoc_url="/redoc",
        openapi_url="/openapi.json",
        lifespan=lifespan,
        contact={"name": "PuzzleForge", "url": "https://github.com/ZaO-hub/ai-puzzle-forge"},
        license_info={"name": "MIT"},
    )
    app.state.container = container
    app.state.started_at = time.monotonic()

    app.add_middleware(
        CORSMiddleware,
        allow_origins=settings.cors_origins,
        allow_credentials=False,
        allow_methods=["*"],
        allow_headers=["*"],
        expose_headers=["X-Request-ID", "X-Response-Time-Ms"],
    )

    @app.middleware("http")
    async def observability(request: Request, call_next):
        request_id = request.headers.get("x-request-id") or uuid.uuid4().hex[:16]
        request.state.request_id = request_id
        declared = request.headers.get("content-length")
        if declared and declared.isdigit() and int(declared) > settings.request_body_limit_kb * 1024:
            return JSONResponse(
                status_code=413,
                content={
                    "error": {
                        "code": "payload_too_large",
                        "message": f"request body exceeds {settings.request_body_limit_kb} KB",
                        "request_id": request_id,
                    }
                },
            )
        started = time.perf_counter()
        try:
            response = await call_next(request)
        except Exception:
            log.exception("unhandled error request_id=%s path=%s", request_id, request.url.path)
            raise
        elapsed_ms = (time.perf_counter() - started) * 1000
        container.analytics.record_latency(elapsed_ms)
        response.headers["X-Request-ID"] = request_id
        response.headers["X-Response-Time-Ms"] = f"{elapsed_ms:.1f}"
        return response

    @app.exception_handler(AppError)
    async def handle_app_error(request: Request, exc: AppError) -> JSONResponse:
        headers = {}
        if isinstance(exc, RateLimited):
            headers["Retry-After"] = str(exc.details.get("retry_after_seconds", 60))
        return JSONResponse(
            status_code=exc.status_code,
            headers=headers,
            content={
                "error": {
                    "code": exc.code,
                    "message": exc.message,
                    "details": exc.details,
                    "request_id": getattr(request.state, "request_id", None),
                }
            },
        )

    @app.exception_handler(RequestValidationError)
    async def handle_validation_error(request: Request, exc: RequestValidationError) -> JSONResponse:
        return JSONResponse(
            status_code=422,
            content={
                "error": {
                    "code": "validation_failed",
                    "message": "request payload is invalid",
                    "details": {
                        "errors": [
                            {
                                "loc": [str(part) for part in error.get("loc", [])],
                                "msg": error.get("msg", ""),
                                "type": error.get("type", ""),
                            }
                            for error in exc.errors()
                        ]
                    },
                    "request_id": getattr(request.state, "request_id", None),
                }
            },
        )

    app.include_router(system.router)
    app.include_router(puzzle_bank.router)
    app.include_router(puzzles.router)
    app.include_router(sessions.router)
    app.include_router(runs.router)
    app.include_router(sandbox.router)
    app.include_router(players.router)
    app.include_router(analytics.router)
    app.include_router(admin.router)

    @app.get("/", include_in_schema=False)
    def index() -> dict[str, str]:
        return {
            "name": settings.app_name,
            "version": settings.version,
            "docs": "/docs",
            "health": "/v1/health",
        }

    return app


app = create_app()


if __name__ == "__main__":  # pragma: no cover
    import uvicorn

    settings = get_settings()
    uvicorn.run("app.main:app", host=settings.host, port=settings.port, reload=False)
