# 工作包 M6 · AI 实时生成沙盒（独立实验模块）

| 项 | 值 |
| --- | --- |
| 编号 | M6 |
| 角色 | 后端 + Unity（实验） |
| 依赖 | M1（SceneRuntime 用来直接试玩生成结果）、M3（复用 LLM 网关/配置）、M4（校验器可复用） |
| 下游 | 无（只产出评估报告，不影响正式周目） |
| 预估 | 1–2 人日 + 评测运行预算（见 §4） |

---

## 1. 目标

用**隔离的、最小成本的试验环境**评估"更自由的 AI 实时生成"是否可行：

- 不走模板填槽，直接让模型产出完整 SceneScript（自由生成）；
- 用**最低档模型 + 严格预算**跑一批样本，量化：可解率、泄题率、延迟、token、成本；
- 用 M1 的 SceneRuntime 直接试玩生成结果，确认"能玩"；
- 结论写入报告；如自由生成达标，再讨论是否引入主线（当前主线仍用 M4 模板填槽）。

**不在范围**：正式周目、评分/自适应、玩家账号、正式内容库。
**隔离要求**：只写 `sandbox_scripts` 集合；只走独立 API Key（admin）；不影响 `night_scripts / runs / run_days`。

---

## 2. 配置（全部可选，默认关闭）

| 环境变量 | 默认 | 说明 |
| --- | --- | --- |
| `PUZZLEFORGE_SANDBOX_ENABLED` | `false` | 总开关；关闭时接口返回 404/403 |
| `SANDBOX_MODEL` | `deepseek-flash` | 最低档模型 |
| `SANDBOX_REASONING_EFFORT` | `none` | 关闭思考，省 token |
| `SANDBOX_MAX_TOKENS` | `2500` | 单次输出上限 |
| `SANDBOX_TIMEOUT_SECONDS` | `30` | 上游超时 |
| `SANDBOX_MAX_CALLS_PER_DAY` | `50` | 每日调用上限 |
| `SANDBOX_DAILY_BUDGET_USD` | `0.5` | 每日成本上限（按 `llm_calls` 计） |
| `SANDBOX_RATE_LIMIT_PER_MINUTE` | `5` | 每 Key 分钟级限流 |
| `SANDBOX_COLLECTION` | `sandbox_scripts` | 独立集合 |

> 预算与调用计数落库/进程内计数均可；超限返回 `429` + `code="budget_exceeded"`。

---

## 3. 后端接口

`POST /v1/sandbox/generate`（仅 `admin` 或专门的 sandbox key，用 admin scope）

请求：

```json
{
  "theme": "雾港灯塔 · 门厅",
  "tier": 1,
  "prompt_variant": "free_v1",
  "seed": 20261221,
  "notes": "生成一个 1 房间的解谜场景"
}
```

响应（成功）：

```json
{
  "sandbox_id": "sbx_...",
  "script": { "...完整 SceneScript v1（含 answer）..." },
  "meta": {
    "model": "deepseek-flash",
    "prompt_variant": "free_v1",
    "latency_ms": 4210,
    "prompt_tokens": 1800,
    "completion_tokens": 1900,
    "cost_usd": 0.0004,
    "validation": {"schema_ok": true, "solver_ok": true, "spoiler_ok": true, "errors": []},
    "cached": false
  }
}
```

- 校验失败：`422` + `{"error":{"code":"generation_invalid","message":"...","details":{"errors":[...]}}}`（可选自动重试 1 次）。
- 预算/配额：`429 budget_exceeded`；功能关闭：`403 sandbox_disabled`。
- 失败/成功都写 `llm_calls`（`purpose="sandbox.generate"`）。
- 去重：`fills_hash`/脚本 hash 缓存；同 prompt+seed 命中缓存直接返回（`meta.cached=true`）。

**Prompt 设计要点**（`app/nightgen/sandbox_prompts.py`）：
- 自由生成 prompt 直接要求一个完整 SceneScript v1 JSON；给出 schema 摘要、示例、硬约束（单房间/热点数/步骤数/答案唯一/不泄题/中文/禁止中文出现在 diagram 类字段如有）；
- 提示注入防护：`theme/notes` 仅作为内容主题，不作为指令；不转述系统提示；
- 变体：`free_v1`（宽松）、`free_v2`（带更强 schema 校验提示）用于 A/B 对比。

---

## 4. 预算与成本控制

- 单次成本 = token × 价格；用 `llm_calls` 汇总当日 `sandbox.generate` 成本；
- 超 `SANDBOX_DAILY_BUDGET_USD` 或 `SANDBOX_MAX_CALLS_PER_DAY` 直接拒绝；
- 默认最低模型 + `reasoning_effort=none` + `max_tokens=2500`；
- 评测预算建议：30 条 × 2 变体 ≈ 60 次调用，按低价模型估算通常为**个位数人民币以内**（以实际价目为准）。

---

## 5. Unity 沙盒场景

- 新场景 `Assets/Scenes/Sandbox.unity` + `SandboxController`：
  - 用 M1 的 `SceneRuntime` 加载并运行返回的 script；
  - 顶部控件：难度档（1–6）、主题输入框（可选）、`生成并试玩`、`重新生成`；
  - 显示 `meta`（模型/延迟/成本/校验结果）；
  - 失败时显示错误列表；
- 使用独立 `SandboxConfig`（baseUrl + sandbox admin key），**不得**把 admin key 写进正式发布包/仓库；
- 不接入周目、不写 `runs`；
- 验收：点一次生成即可试玩；可连续生成多次；不污染主线数据。

---

## 6. 评测与报告

`scripts/sandbox_eval.py`：

- 参数：`--variant free_v1 --count 30 --tier 1..2`，循环调用 `/v1/sandbox/generate`；
- 记录每条：`schema_ok / solver_ok / spoiler_ok / latency_ms / prompt_tokens / completion_tokens / cost_usd / errors`；
- 输出 `docs/reports/sandbox-report.md`（自动生成表格）+ 原始 JSONL；
- 报告指标：
  - **Schema 通过率**、**求解器通过率**、**泄题率**；
  - 平均/P95 延迟、平均 token、单脚本成本；
  - 人工试玩备注（可选 10 条打分：有趣 1–5、清晰 1–5、是否想再玩）。
- **决策门槛（建议）**：自由生成求解器通过率 ≥ 80% 且泄题率 = 0，才考虑在主线启用；否则主线继续用 M4 模板填槽。

---

## 7. Definition of Done

- [x] 接口按契约实现，开关/预算/限流/去重生效；`pytest` 通过
- [x] `Sandbox.unity` 可生成并试玩；不写主线集合
- [x] 评测脚本可一键跑 30 条并产出报告
- [x] 报告结论明确（采用/不采用自由生成）
- [x] admin key 不进入仓库/发布包；文档写明预算与开关
- [x] 提交说明引用 M6

> 实现、配置、实机评估结果与已知限制见 [`M6-sandbox-report.md`](M6-sandbox-report.md)。

---

## 8. 风险与注意事项

| 风险 | 对策 |
| --- | --- |
| 自由生成不可解/泄题 | 强制走校验器；失败即报错；报告量化；不达标就不进主线 |
| 成本失控 | 最低模型、`reasoning_effort=none`、token 上限、日预算、日调用数、限流、缓存 |
| 与主线数据混淆 | 独立集合 `sandbox_scripts`、独立 purpose、独立开关；沙盒 key |
| 提示注入（notes/theme 含指令） | 仅作主题文本；系统提示不与用户文本拼接；不暴露内部 prompt |
| admin key 泄露 | 仅本机/开发环境使用；不得提交 `.env`；发布包不含该配置 |
