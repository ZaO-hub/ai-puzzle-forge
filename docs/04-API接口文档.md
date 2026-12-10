# 04 · API 接口文档

- Base URL（本地）：`http://127.0.0.1:8077`
- 交互式文档：`/docs`（Swagger UI）、`/redoc`、`/openapi.json`
- 内容类型：`application/json; charset=utf-8`
- 时间格式：ISO-8601 UTC，例如 `2026-12-09T18:30:45.393676Z`

## 1. 鉴权

所有业务接口都需要 API Key，二选一：

```http
X-API-Key: pf_dev_xxxxxxxxxxxxxxxx
Authorization: Bearer pf_dev_xxxxxxxxxxxxxxxx
```

Key 由管理员签发（`POST /v1/admin/keys`），**明文只返回一次**，服务端只存加盐 SHA-256。

### Scope 矩阵

| Scope | 允许的操作 | 默认授予的角色 |
| --- | --- | --- |
| `puzzle:read` | 浏览题目、查看单题（不含答案） | `unity-client` |
| `puzzle:write` | 生成题目、给题目打分 | `content-designer` |
| `puzzle:admin` | 查看答案与解析（写审计日志） | `admin` |
| `session:write` | 开局、答题、请求提示、给题目评分 | `unity-client` |
| `profile:read` | 读取玩家档案与推荐 | `unity-client` |
| `telemetry:write` | 上报埋点 | `unity-client` |
| `analytics:read` | 看板、单题分析、难度校准 | `analyst` / `content-designer` |
| `admin` | 签发/吊销 Key，隐式拥有全部权限 | `admin` |

请求示例：

```bash
curl -s http://127.0.0.1:8077/v1/health
curl -s -H "X-API-Key: $KEY" http://127.0.0.1:8077/v1/meta
```

## 2. 接口总表

| # | 方法 | 路径 | Scope | 说明 |
| --- | --- | --- | --- | --- |
| 1 | GET | `/v1/health` | 公开 | 存活与依赖探针 |
| 2 | GET | `/v1/meta` | 公开 | 题型/主题/语言/scope 目录 |
| 3 | POST | `/v1/puzzles/generate` | `puzzle:write` | 生成一道题（`include_solution` 需 `puzzle:admin`） |
| 4 | GET | `/v1/puzzles` | `puzzle:read` | 题目列表（类型/难度/标签/标题过滤） |
| 5 | GET | `/v1/puzzles/{id}` | `puzzle:read` | 单题详情（无答案） |
| 6 | POST | `/v1/puzzles/{id}/reveal` | `puzzle:admin` | 查看答案与解析（审计） |
| 7 | POST | `/v1/puzzles/{id}/rate` | `session:write` | 质量评分 1-5 |
| 8 | POST | `/v1/sessions` | `session:write` | 开局，返回个性化关卡组 |
| 9 | GET | `/v1/sessions/daily` | `session:write` | 每日挑战（当日全服同题，确定性地从题池选取） |
| 10 | GET | `/v1/sessions/{id}` | `session:write` | 恢复对局 |
| 11 | POST | `/v1/sessions/{id}/attempts` | `session:write` | 提交答案 |
| 12 | POST | `/v1/sessions/{id}/hints` | `session:write` | 解锁下一级提示 |
| 13 | GET | `/v1/players/{id}/profile` | `profile:read` | 玩家评分/段位/偏好 |
| 14 | GET | `/v1/players/{id}/recommendations` | `profile:read` | 可解释推荐 |
| 15 | POST | `/v1/events` | `telemetry:write` | 批量埋点 |
| 16 | GET | `/v1/analytics/overview` | `analytics:read` | 概览看板 |
| 17 | GET | `/v1/analytics/puzzles/{id}` | `analytics:read` | 单题预期 vs 实际 |
| 18 | GET | `/v1/analytics/calibration` | `analytics:read` | 难度漂移榜 |
| 19 | POST | `/v1/admin/keys` | `admin` | 签发 Key |
| 20 | GET | `/v1/admin/keys` | `admin` | Key 列表（无密钥） |
| 21 | DELETE | `/v1/admin/keys/{id}` | `admin` | 吊销 Key |

## 3. 错误格式

所有非 2xx 响应统一为：

```json
{
  "error": {
    "code": "validation_failed",
    "message": "request payload is invalid",
    "details": { "errors": [{ "loc": ["body", "difficulty"], "msg": "Input should be <= 100", "type": "less_than_equal" }] },
    "request_id": "3f8b2c1d4e5a6b7c"
  }
}
```

| HTTP | code | 触发场景 |
| --- | --- | --- |
| 401 | `unauthorized` | 缺 Key / Key 无效 / 已吊销 / 过期 |
| 403 | `forbidden` | scope 不足，或非 admin 请求 `include_solution` |
| 404 | `not_found` | 题目/会话/Key 不存在 |
| 409 | `conflict` | 重复解锁提示、重复提交已解出的题、会话已结束 |
| 422 | `validation_failed` | 参数校验失败 |
| 413 | `payload_too_large` | 请求体超过 256KB |
| 429 | `rate_limited` | 超过每分钟配额（带 `Retry-After`） |
| 503 | `upstream_unavailable` | 上游不可用 |

响应头：`X-Request-ID`（请求追踪）、`X-Response-Time-Ms`（服务端耗时）。

## 4. 核心接口详解

### 4.1 生成谜题

```http
POST /v1/puzzles/generate
```

| 字段 | 类型 | 默认 | 说明 |
| --- | --- | --- | --- |
| `theme` | string | `失落文明` | 主题，必须是 `/v1/meta` 中的 `themes` |
| `puzzle_type` | enum | 随机 | `sequence/cipher/logic_order/riddle/wordplay` |
| `difficulty` | int 1-100 | 50 | 目标难度 |
| `locale` | string | `zh-CN` | 内容语言 |
| `tags` | string[] | `[]` | 附加标签，≤ 8 |
| `player_id` | string? | null | 若按玩家水平生成，可传入 |
| `avoid_titles` | string[] | `[]` | 避免重复标题 |
| `include_solution` | bool | false | 需 `puzzle:admin` |

响应（`include_solution=true` 时）：

```json
{
  "id": "pz_bf79598e7a5f8ef6a6",
  "title": "铜锁的第四位",
  "narrative": "你是寻宝人，此刻正身处刻着壁画的墓道尽头……",
  "type": "cipher",
  "difficulty": 55,
  "rating": 1136.4,
  "clues": ["锁盘上显示着一串密文：9103", "钥匙柄上刻着加密规则：对每一位数字 d，计算 (d × 3 + 7) mod 10……"],
  "hints": [
    { "level": 1, "text": "逐位处理：先把加密时最后一步加上去的数减掉……", "penalty": 0.2, "spoiler": false },
    { "level": 2, "text": "对每一位先用 (密文位 - 7) mod 10，再乘以 3 在模 10 下的逆元 7。", "penalty": 0.15, "spoiler": false },
    { "level": 3, "text": "明文的前两位是 4 和 8……", "penalty": 0.1, "spoiler": true }
  ],
  "tags": ["密码", "模运算", "古墓探险"],
  "locale": "zh-CN",
  "estimated_seconds": 177,
  "source": "offline",
  "model": null,
  "created_at": "2026-12-09T18:29:39.354168Z",
  "stats": { "attempts": 0, "solves": 0, "solve_rate": 0, "avg_seconds": 0, "hint_rate": 0, "quality": 0 },
  "answer": "4812",
  "answer_aliases": ["4812"],
  "solution_steps": ["加密公式为 c = (d × 3 + 7) mod 10，需反解 d。", "……"],
  "prompt_version": null
}
```

> 默认（非 admin）响应**不含** `answer` / `answer_aliases` / `solution_steps`。

### 4.2 开局

```http
POST /v1/sessions
{"player_id": "demo-player", "mode": "story", "size": 5, "theme": "古墓探险", "difficulty_offset": 0}
```

响应：

```json
{
  "id": "sess_2e5f077f4e5015cf1d",
  "player_id": "demo-player",
  "mode": "story",
  "status": "active",
  "current_index": 0,
  "puzzle_ids": ["pz_...", "pz_..."],
  "puzzles": [ { "id": "pz_...", "title": "雾中的字谜", "difficulty": 39, "rating": 1023.2, "clues": ["..."], "hints": ["..."], "stats": {} } ],
  "target_rating": 1052.8,
  "created_at": "2026-12-09T18:30:45.393676Z",
  "completed_at": null
}
```

- `size` 1-10；`difficulty_offset` -30~+30（Elo 点），用于活动关卡整体调难。
- 内容池不足时服务端会即时生成补齐（响应会稍慢，通常 < 3s/题）。
- `mode=story` 时题目按评分升序排列，形成难度爬坡。

### 4.3 提交答案

```http
POST /v1/sessions/{session_id}/attempts
```

```json
{ "puzzle_id": "pz_...", "answer": "4812", "time_spent_seconds": 96.4, "hints_used": 1 }
```

响应：

```json
{
  "attempt_id": "at_08185559dc36757992",
  "puzzle_id": "pz_...",
  "correct": true,
  "feedback": "漂亮，你抓住了线索之间的关键联系。 解析：……",
  "score": 80.0,
  "hints_used": 1,
  "time_spent_seconds": 96.4,
  "rating_before": 1180.3,
  "rating_after": 1188.5,
  "rating_delta": 8.2,
  "streak": 1,
  "explanation": "解析：……",
  "next_puzzle": { "id": "pz_...", "title": "低语的密码盘", "difficulty": 48 },
  "session_complete": false
}
```

判定规则：

- 答案归一化后与 `answer` 或任一 `answer_alias` 相等（全半角、空格、中英标点、`→ - 、` 分隔符均忽略）；
- 同一局内已答对的题重复提交返回 `409`；
- 答错可重试，每次都会影响评分；
- `hints_used` 取「会话中已解锁等级数」与「客户端上报」的较大值，防止少报。

### 4.4 请求提示

```http
POST /v1/sessions/{session_id}/hints
{"puzzle_id": "pz_..."}          // 省略 level 表示自动升一级
```

```json
{
  "puzzle_id": "pz_...",
  "level": 1,
  "text": "逐位处理：先把加密时最后一步加上去的数减掉，再处理乘法。",
  "penalty": 0.2,
  "total_penalty": 0.2,
  "hints_used": 1,
  "max_level": 3
}
```

- 重复请求已解锁等级 → `409`；三级用尽后再请求 → `409`。
- 累计扣分 20% / 35% / 45%，直接作用于本题得分，并降低 Elo 胜率权重。

### 4.5 分析接口

`GET /v1/analytics/overview?days=7`

```json
{
  "generated_puzzles": 120,
  "active_puzzles": 118,
  "active_players": 42,
  "sessions": 96,
  "attempts": 431,
  "solve_rate": 0.681,
  "avg_attempt_seconds": 74.3,
  "hint_rate": 0.312,
  "llm_calls": 130,
  "llm_cost_usd": 1.68,
  "p95_latency_ms": 63.2,
  "daily": [{ "date": "2026-12-04", "sessions": 12, "attempts": 58, "solves": 40, "players": 9 }],
  "top_tags": [{ "tag": "数字", "attempts": 88 }]
}
```

`GET /v1/analytics/calibration` 返回难度漂移最严重的题：

```json
{
  "rows": [
    { "puzzle_id": "pz_...", "title": "沉默的数列", "attempts": 24,
      "expected_solve_rate": 0.62, "observed_solve_rate": 0.91,
      "delta": 0.29, "rating": 1080.4 }
  ],
  "mean_abs_delta": 0.087
}
```

`delta > 0` = 比模型预期更容易（需要上调难度或降 rating）。

### 4.6 签发 Key

```http
POST /v1/admin/keys
{"name": "unity-prod", "role": "unity-client", "expires_days": 365}
```

```json
{
  "api_key": "pf_prod_9fNrnY2mp-HZHweV_fJXzkDeLkdLwZB2",
  "key": { "id": "key_...", "name": "unity-prod", "role": "unity-client", "scopes": ["profile:read","puzzle:read","session:write","telemetry:write"], "created_at": "..." },
  "note": "包含明文密钥，仅此一次返回，请立即保存。"
}
```

## 5. 限流与配额

- 默认 **600 请求/分钟/Key**（`PUZZLEFORGE_RATE_LIMIT_PER_MINUTE`），滑动窗口；
- 超限返回 `429`，`Retry-After`（秒）告知重试时间；
- 生成接口建议单独配额（LLM 成本高），生产环境按 Key 分桶并加日预算。

## 6. 版本与兼容

- 路径版本 `/v1`；新增字段向后兼容，删除/改语义才升 `/v2`。
- 客户端应容忍未知字段（Unity DTO 未声明字段会被忽略）。
- 枚举值只增不改；新增题型时旧客户端需降级为「未知类型」展示。

## 7. 错误排查速查

| 现象 | 原因 | 处理 |
| --- | --- | --- |
| 401 且 Key 看起来正确 | Key 有前缀空格/换行 | 用 `curl -H "X-API-Key: $KEY"` 前 `echo -n` 检查 |
| 403 `forbidden` | 用了 `unity-client` 调生成接口 | 换 `content-designer` / `admin` Key |
| 409 提示已用尽 | 三级提示都已解锁 | 前端隐藏提示按钮 |
| 422 `difficulty` | 传了 0 或 >100 | 限制 1-100 |
| 503 / 生成很慢 | LLM 超时后降级 | 看 `/v1/analytics/overview` 的 `llm_calls` 与失败日志 |
| `answer` 字段缺失 | 非 admin 调用 | 属预期行为 |
