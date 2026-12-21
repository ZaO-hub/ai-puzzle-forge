# M6 · AI 实时生成沙盒实现与实机评估报告

| 项 | 值 |
| --- | --- |
| 日期 | 2026-12-22 |
| 对应工作包 | M6 · AI 实时生成沙盒（独立实验模块） |
| 模型 | DeepSeek `deepseek-flash`，`reasoning_effort=none`，`max_tokens=2500` |
| 开关 | 默认关闭；需 `PUZZLEFORGE_SANDBOX_ENABLED=true` |
| 隔离集合 | `sandbox_scripts`（不写 `night_scripts / runs / run_days`） |

## 1. 后端实现

| 文件 | 说明 |
| --- | --- |
| `server/app/sandbox.py` | `SandboxService`：开关、限流、日调用数/日成本预算、prompt+seed 缓存、LLM 调用、SceneScript 校验、沙盒入库 |
| `server/app/nightgen/sandbox_prompts.py` | `free_v1` / `free_v2` 自由生成 prompt；完整 SceneScript schema 摘要 + 注入防护 |
| `server/app/routes/sandbox.py` | `POST /v1/sandbox/generate`，仅 `admin` scope |
| `server/app/schemas.py` | 沙盒请求/响应/validation/meta DTO |
| `server/app/errors.py` | `sandbox_disabled`(403) / `budget_exceeded`(429) / `generation_invalid`(422) |
| `server/app/llm.py` | `complete_json` 支持 sandbox 专用 `model / reasoning_effort / timeout_seconds` 覆盖，不影响主线配置 |
| `server/app/config.py` | 全部 `SANDBOX_*` 配置（默认关闭） |
| `scripts/sandbox_eval.py` | 一键评估脚本：调用 N 次、记录 JSONL、输出 Markdown 报告与采用结论 |

### 1.1 接口

```http
POST /v1/sandbox/generate
X-API-Key: <admin key>
Content-Type: application/json

{
  "theme": "雾港灯塔 · 门厅",
  "tier": 1,
  "prompt_variant": "free_v1",
  "seed": 20261221,
  "notes": "生成一个 1 房间的解谜场景"
}
```

成功响应包含 `sandbox_id`、完整 `script` 与 `meta`（模型、变体、延迟、prompt/completion tokens、成本、`validation {schema_ok, solver_ok, spoiler_ok, errors}`、`cached`）。

- 同 prompt + seed（含 theme/tier/variant/notes/model/prompt 版本）命中缓存，直接返回 `cached=true`；
- 生成脚本校验失败返回 422 `generation_invalid`，details 含 errors 以及最后一次调用的 token/成本/延迟；
- 每日调用数 / 每日成本超限、分钟级限流统一返回 429 `budget_exceeded`；
- 功能关闭返回 403 `sandbox_disabled`；
- 上游 LLM 不可用返回 503 `upstream_unavailable`；
- 所有上游调用（成功/失败）都走 `llm_calls`，`purpose="sandbox.generate"`，用于日预算统计与成本分析。

### 1.2 配置

见 `.env.example` 的 M6 段落：

```text
PUZZLEFORGE_SANDBOX_ENABLED=false
SANDBOX_MODEL=deepseek-flash
SANDBOX_REASONING_EFFORT=none
SANDBOX_MAX_TOKENS=2500
SANDBOX_TIMEOUT_SECONDS=30
SANDBOX_MAX_CALLS_PER_DAY=50
SANDBOX_DAILY_BUDGET_USD=0.5
SANDBOX_RATE_LIMIT_PER_MINUTE=5
SANDBOX_COLLECTION=sandbox_scripts
```

> memory backend 下日计数/缓存在进程重启后清空；mongo backend 会延续。

### 1.3 校验与归一化

- 自由生成使用 M4 的 `validate_scene_script`（结构、引用、BFS、泄题、难度一致性）与 `solve_bfs`；
- 服务端只补齐/重算 `sandbox` 元数据（script_id/template_id/title/cycle/day/tier/theme/meta counts），不改动机房间、机关、effect、答案和叙事；
- `validation` 拆分为：
  - `schema_ok`：除 BFS/泄题外的结构/引用/机关参数/难度错误；
  - `solver_ok`：BFS 可达；
  - `spoiler_ok`：intro/前两条 hint 未泄题；
- 校验失败最多自动重试 1 次；仍失败则返回 422 并保留 invalid 记录在沙盒集合（不进入主线）。

## 2. Unity 沙盒场景

新增：

- `Assets/Scripts/PuzzleForge/Sandbox/SandboxConfig.cs`：独立 baseUrl + sandbox admin key + timeout + 默认 tier/theme
- `Assets/Scripts/PuzzleForge/Sandbox/SandboxController.cs`：代码构建顶部控件（难度档 1–6、主题输入框、`生成并试玩`、`重新生成`）、meta 展示、错误列表、加载遮罩；用 M1 `SceneRuntime` + `SceneView` 加载并试玩生成的脚本
- `Assets/Scenes/Sandbox.unity`
- `Assets/PuzzleForge/SandboxConfig.asset`（key 留空，真实 admin key 不得提交）
- `PuzzleForge > Setup Sandbox Scene` 菜单用于重建场景

使用方式：

1. 后端设置 `PUZZLEFORGE_SANDBOX_ENABLED=true` 并启动；
2. 本地在 `Assets/PuzzleForge/SandboxConfig.asset` 填入沙盒 admin key（不要提交）；
3. 打开 `Assets/Scenes/Sandbox.unity`，Play，选择难度档与主题，点“生成并试玩”。

## 3. 实机评估（DeepSeek 真实调用）

### 3.1 第一次试跑（prompt 未包含完整 mechanism_id/params 示例）

2 次调用均 422，失败原因：

- `hotspot.mechanism` 缺少/写错 `mechanism_id`；
- `symbol_lock.params.slots` 缺失；
- 随之 goals 不可达。

### 3.2 加强 prompt 后

在 `sandbox_prompts.py` 的 schema 摘要中补全：

- `kind=mechanism` 热点必须带 `mechanism_id` 并引用 `mechanisms[].id`；
- 三种机关 params 的精确字段；
- use_target rules / accepts / effects item 引用；
- goal 必须由 effect 或 reward 产生。

使用 `free_v1`、tier 1、`deepseek-flash` 实机调用 4 次结果：

| # | HTTP | schema | solver | spoiler | latency | cost |
| ---: | ---: | --- | --- | --- | ---: | ---: |
| 0 | 200 | True | True | True | 4361 ms | $0.019248 |
| 1 | 200 | True | True | True | 5846 ms | $0.024968 |
| 2 | 200 | True | True | True | 6328 ms | $0.023637 |
| 3 | 200 | True | True | True | 4563 ms | $0.017747 |

汇总（见 [`docs/reports/sandbox-report.md`](../../docs/reports/sandbox-report.md) 与 [`sandbox-raw.jsonl`](../../docs/reports/sandbox-raw.jsonl)）：

- HTTP 200 / Schema / 求解器通过率：**4/4（100%）**
- 泄题率（成功脚本中）：**0/4（0%）**
- 平均延迟：**5274.5 ms**，P95：**6328 ms**
- 平均 tokens：prompt **1655** / completion **1726.2**
- 平均单脚本成本（按项目内配置价目）：**$0.0214**
- 总成本：**$0.0856**

### 3.3 结论

- 本样本（`free_v1`、tier 1、4 条）满足 M6 建议门槛“求解器通过率 ≥ 80% 且泄题率 = 0”；
- 因此结论为：**建议进入主线采用评估**，但样本量小且只覆盖 tier 1 / free_v1，**不建议直接替换 M4 模板填槽主线**；建议扩大到 30 条 × 两变体、覆盖多 tier，并补充人工试玩评分后再决策；
- 当前主线仍使用 M4 模板填槽；沙盒只写 `sandbox_scripts`，不影响正式周目。

## 4. 评测脚本

```bash
# 后端需先启用 sandbox 并启动
PUZZLEFORGE_SANDBOX_ENABLED=true python -m uvicorn app.main:app --port 8077

# 另开终端
python scripts/sandbox_eval.py \
  --base-url http://127.0.0.1:8077 \
  --api-key <admin-key> \
  --variant free_v1 --count 30 --tier-min 1 --tier-max 2 \
  --report docs/reports/sandbox-report.md \
  --jsonl docs/reports/sandbox-raw.jsonl
```

脚本记录每条（含 422/429）的 schema/solver/spoiler、延迟、token、成本、错误，输出 Markdown 报告与原始 JSONL，并自动给出采用/不采用结论。

## 5. 测试

新增 `server/tests/test_sandbox.py`，覆盖：

- 默认关闭返回 403 `sandbox_disabled`；
- 生成成功、meta/validation、`llm_calls` purpose、缓存命中不重复计费；
- 只写 `sandbox_scripts`，不写 `night_scripts / runs / run_days`；
- 非法脚本重试后 422 `generation_invalid`，invalid 记录留存；
- 日调用限额、日成本预算、分钟限流均返回 429 `budget_exceeded`；
- LLM 不可用返回 503；
- prompt 注入边界：notes 只作为数据、不进入 system prompt。

后端全量测试：**106 passed**。

## 6. 已知限制

- 本次实机只跑了 4 条 `free_v1` + tier 1；`free_v2` 与 30 条全量评估尚未执行（脚本已支持）；
- Unity `Sandbox.unity` 已编译并生成，但本次未在 Play Mode 中自动点击联网生成（需本机配置 sandbox admin key 后手动试玩）；
- 日预算/限流在 memory backend 下重启即重置，生产需使用 mongo backend；
- LLM 生成质量有随机性，M6 采用结论必须扩大样本并加入人工试玩评分。

## 7. 提交

```text
feat(M6): isolated realtime generation sandbox with budget, cache, validation and Unity scene
```
