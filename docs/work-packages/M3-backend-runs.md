# 工作包 M3 · 后端 Run / 评分 / 自适应 / 结局

| 项 | 值 |
| --- | --- |
| 编号 | M3 |
| 角色 | 后端（FastAPI + MongoDB / 现有 Store 抽象） |
| 依赖 | `00-shared-contracts.md`（§2–§5、§7）；M5/M4 提供的 `night_scripts`、`endings` 数据 |
| 下游 | M2（消费用 Run API）、M4（导入生成脚本）、M6（复用 LLM 网关与校验器） |
| 预估 | 2–3 人日 / 约 200–350k 开发 token |

---

## 1. 目标

服务端权威化整个周目：创建/恢复 Run、按天发脚本、接收当日 metrics、计算 DayScore、维护灯油/周期/结局、执行难度自适应与“雾潮”，并提供埋点与统计。

**不在范围**：SceneScript 生成与校验（M4）、客户端 UI（M2）、场景运行时（M1）、沙盒实验（M6）。

---

## 2. 现有可复用件

- `app/storage.py`：`Store` 抽象（memory/mongo 双后端）与索引机制；
- `app/security.py`：Key/scope/限流（Run 接口复用 `session:write`，事件用 `telemetry:write`，统计用 `analytics:read`）；
- `app/difficulty.py`：Elo 公式（可复用 `expected_score` 思路）；本项目数值以 00 §4 为准，建议在 `app/runs/scoring.py` 独立实现；
- `app/analytics.py`：概览/事件；
- 错误体系（`AppError` 家族）与统一错误信封。

---

## 3. 数据模型（最小集合）

### `runs`

| 字段 | 说明 |
| --- | --- |
| `_id` | `run_…` |
| `player_id` | 字符串 |
| `status` | `active` / `ended` |
| `ending_id` | `null` / `end_1`…`end_4` |
| `day` | 当前待玩天数（1 起）；ended 时保留最后一天 |
| `cycle` | 当前周期（1–3；>15 天时为 4） |
| `lives` | 0–3 |
| `skill_rating` | Elo（初始 1200） |
| `tier_curve` | 每天实际 tier 列表；day 16 起记录雾潮后的 tier |
| `cycle_scores` | `[{"cycle":1,"scores":[…],"average":72.1,"passed":true}]` |
| `used_script_ids` | 本局已经用过的 script_id；整局不重复，只有脚本池耗尽才回退复用 |
| `created_at` / `updated_at` / `ended_at` | UTC |

### `run_days`

| 字段 | 说明 |
| --- | --- |
| `_id` | `run_id + "_" + day`（天然幂等键） |
| `run_id` / `day` / `cycle` / `tier` / `script_id` | — |
| `metrics` | 客户端提交的原始 metrics |
| `components` | `{completion, speed, hint, mistake, investigation}` |
| `score` | DayScore（1 位小数） |
| `survey` | null / easy / ok / hard |
| `lives_before/after` | 灯油变化 |
| `next_tier` | 计算出的次日档位 |
| `completed_at` | — |

### `night_scripts`（写入方 M4 / 导入方 M5）

`script_id`、`template_id`、`tier`、`cycle_min/max`（适用周期）、`script`（完整 SceneScript，含 answers）、`status`（`active`/`quarantined`）、`source`（`template`/`llm`/`manual`）、`model`、`created_at`。

### `endings`

`_id`（`end_1`…`end_4`）、`title`、`text`、`trigger_rule`（仅文档用途）。

> 索引：`runs(player_id, updated_at)`、`run_days(run_id, day)` 唯一、`night_scripts(tier, status)`、`events(run_id)`。

---

## 4. 核心逻辑

### 4.1 创建 / 恢复

- `POST /v1/runs {player_id}`：新建（`day=1, cycle=1, lives=3, skill=1200, tier=1, status=active`）；若该 player 已有 active run → 返回已有 run（也可按契约返回 409，二选一并在响应注明；建议**返回已有 run**，避免重复开档）。
- `GET /v1/runs/{id}`：返回 RunState。

### 4.2 取当日内容

- 校验 `run.status == active` 且 `day == run.day`，否则 409；
- 计算/取得当日 `tier`（第 1 天 = 1；其余见 §4.4 的 `next_tier`，存于 run 中）；
- 选脚本：
  - **默认按需生成**（`generate_daily_scripts=true`）：按当前 `run_id/day/tier/cycle` 在可用模板里选一个，避开最近 3 天的模板与机制签名（越近权重越高），用 run+day 派生的 variant 调用 Nightgen；生成脚本会写入 `night_scripts` 并在同一局记录已用 id；
  - 生成失败或关闭该开关时，才从 `night_scripts` 中按旧逻辑选择：优先当前/最近 tier 中未在 `used_script_ids` 出现的脚本，同 tier 内优先当前 cycle，再用最近 3 天的 template_id 与机制组合签名做多样性排序；脚本池耗尽才回退复用；
  - 无匹配 → 依次放宽 `tier±1` → 任意 active；仍无 → 503 `upstream_unavailable`（提示内容库为空）；
- 返回 `DayPayload`，`script` 原样返回（含 answers，见 00 §5.2 的 P1 说明）。

### 4.3 当日结算（核心）

伪代码：

```
if (run_id, day) already completed: return stored result      # 幂等
if run.status != active or day != run.day: 409
metrics = validate(body.metrics)
C = solved / max(1, total)
T = clamp(1 - max(0, duration - expected) / (2*expected), 0, 1)
H = clamp(1 - 0.15*hint_levels_used, 0.3, 1)
M = clamp(1 - 0.08*wrong_attempts, 0.3, 1)
I = investigations_total == 0 ? 1 : investigations_done / investigations_total
score = round(100*(0.35*C + 0.25*T + 0.15*H + 0.15*M + 0.10*I), 1)
lives_before = run.lives
if body.abandoned: score = 0.0
lives_delta = -1 if (body.abandoned or score < 50) else 0
lives_after = clamp(lives_before + lives_delta, 0, 3)

# 能力更新（用当日 tier 的 D）
D = 1000 + (tier-1)*100
E = 1/(1+10**((D - run.skill_rating)/400))
run.skill_rating = clamp(run.skill_rating + 32*(score/100 - E), 800, 1600)

# 次日档位（若 day 是周期末则用于下一周期第 1 天）
if day < 15:
    next_tier = compute_next_tier(run.skill_rating, tier, day+1, survey)
else if day == 15:
    base_tier = tier; next_tier = min(6, base_tier)   # 第 16 天起雾潮
else:  # day > 15
    next_tier = min(6, base_tier + floor((day+1-15)*0.2))

# 周期结算（仅 day ∈ {5,10,15}）
cycle_result = None
if day in (5,10,15):
    scores = five day scores of this cycle
    avg = round(mean(scores), 1)
    passed = avg >= 60
    cycle_result = {cycle, scores, average: avg, threshold: 60, passed, tier_curve: [...], summary_text: ...}
    if passed: run.cycle += 1

# 结局判定（优先级）
if lives_after == 0 or (cycle_result and not passed):
    cycles_passed = passed cycles count (含本次通过)
    ending_id = "end_" + str(cycles_passed+1)        # 0→end_1 … 3→end_4
    run.status = ended; run.ending_id = ending_id
    ending = load_endings(ending_id) + cycles_passed, day
    next = null
else:
    run.day = day + 1
    if day in (5,10,15): run.cycle = next cycle
    run.lives = lives_after
    next = {day: run.day, cycle: run.cycle}

persist run_days, run; return response
```

边界与细则：

- `abandoned=true`：`score=0`，`lives_delta=-1`，`components` 按 0 计算；`next_tier` 仍按规则计算（但周期会因此失分）。
- `day 15` 通过后进入 day 16：`run.cycle = 4`；`base_tier` 存在 `run`（如 `fog_base_tier`）以便第 16 天起继续雾潮；**day 16 起 `cycle` 恒为 null**，无周期总结。
- `end_4`：只有 `cycles_passed == 3` 且 `lives_after == 0`（day > 15 的灯油归零）才触发；15 天后不再有“周期未通过”。
- `validate(body.metrics)`：非负数、整数范围合理；缺失值按 0 处理（`abandoned=false`）。`expected` 取 `night_scripts.script.estimated_seconds`（可由 run_days 记录）。

### 4.4 次日档位

```
cycle_range(day):
  day <= 5  → [1,3]
  day <= 10 → [2,4]
  day <= 15 → [3,5]
  day > 15  → [4,6]

compute_next_tier(S, current_tier, next_day, survey):
  target = nearest_tier(S - 147)                  # tier = round((D-1000)/100)+1
  behavior = clamp(target, current_tier-1, current_tier+1)   # 同周期平滑
  if next_day in (6, 11): behavior = target       # 跨周期边界允许跳
  behavior = clamp(behavior, *cycle_range(next_day))
  if survey in (easy, ok, hard):
      survey_tier = clamp(current_tier + delta(survey), *cycle_range(next_day))
      behavior = round((behavior + survey_tier) / 2)
  return clamp(behavior, *cycle_range(next_day))
```

- `nearest_tier(x) = clamp(round((x - 1000) / 100) + 1, 1, 6)`；`x<1000` → 1，`x>1500` → 6。
- 第 16 天起不调用此函数，按 §4.3 雾潮公式。

---

## 5. 接口清单（实现 00 §5 全部）

| 方法 | 路径 | Scope | 说明 |
| --- | --- | --- | --- |
| POST | `/v1/runs` | session:write | 创建/恢复 |
| GET | `/v1/runs/{run_id}` | session:write | 状态 |
| GET | `/v1/runs/{run_id}/days/{day}` | session:write | 当日 DayPayload |
| POST | `/v1/runs/{run_id}/days/{day}/complete` | session:write | 结算（幂等） |
| POST | `/v1/events`（扩展） | telemetry:write | 事件增加 run_id/day/cycle |
| GET | `/v1/analytics/overview`（扩展） | analytics:read | 周目/结局分布 |
| GET | `/v1/analytics/runs/{run_id}` | analytics:read | 单周目曲线 |
| POST | `/v1/admin/night-scripts` | admin | 批量导入脚本 |
| GET | `/v1/admin/night-scripts` | admin | 列表（不含答案？admin 可含） |

- 错误：`409 conflict`（day 不匹配、run 已结束）、`503 upstream_unavailable`（无内容）、`422 validation_failed`（metrics 非法）。
- 响应 JSON 字段严格按 00 §5；`ending` 文本来自 `endings` 集合（缺省时内置短文案兜底）。

---

## 6. 埋点与统计（扩展）

- `EventIn` 增加可选 `run_id`、`day`、`cycle`；`AnalyticsService.ingest` 原样入库；
- `overview` 增加：`runs_active`、`runs_ended`、`ending_distribution`（4 键计数）、`cycle_pass_rate`、`avg_days_per_run`；
- `GET /v1/analytics/runs/{run_id}` 输出 `[{day, score, tier, lives, survey}]` 与 `cycle_scores`、`ending_id`。

---

## 7. 测试计划（pytest，必须全绿）

1. **评分**：满分/0 分/边界（hint=3、错误多、超时、调查 0 项）、`score` 保留小数；
2. **自适应**：`S` 更新、`next_tier` 平滑（±1）、跨周期边界、survey 修正、雾潮公式、tier 范围 clamp；
3. **结局**：四种触发路径（含周期未通过、灯油归零、15 天后灯油归零）；`ending_id` 与 cycles_passed 对应；
4. **幂等**：同一 `(run,day)` 重复 complete 返回相同结果、不重复扣灯油/不重复加分；
5. **API 流程**（TestClient）：创建→取 day→complete × N→周期→结局；`day` 不匹配 409；无内容 503；
6. **事件扩展**：带 run_id/day 的事件入库；overview 统计正确；
7. **存储兼容**：memory 与 mongo 路径同测试（CI 用 memory）。
- 建议用 fixture 注入固定 `night_scripts`（来自 M5/M4 的样例）避免依赖内容生成。

---

## 8. Definition of Done

- [x] 00 §5 全部接口可用，字段与契约一致；`pytest -q` 全绿
- [x] 四结局在 API 层可复现（测试覆盖）
- [x] 幂等、边界（day 15→16、abandon、灯油 0）覆盖
- [x] 埋点扩展与统计扩展完成
- [x] 内容为空/脚本缺省时的降级与报错清晰
- [x] CLI/文档：如何导入 `night_scripts`、如何跑一个最小周目（curl）
- [x] 提交说明引用 M3

> 实现与验证记录见 [`M3-backend-report.md`](M3-backend-report.md)。

---

## 9. 风险与注意事项

| 风险 | 对策 |
| --- | --- |
| 客户端 metrics 被伪造（单人游戏） | 先接受（P1）；P2 可改为服务端 `/solve` + 服务端重算；score 公式与阈值可配置 |
| day/cycle 边界 off-by-one | 以 `day ∈ {5,10,15}` 为周期结算点；写单测覆盖 15→16；`RunState.day` 语义 = 待玩天数 |
| 雾潮公式争议 | 以 00 §4 为准；常量抽到配置便于调参 |
| 内容库缺失 | 503 + 管理端提示；提供 `seed` 命令导入样例脚本 |
| 重复开档 | `POST /v1/runs` 返回该 player 的 active run |
| 并发提交 | `run_days` 唯一键 + 服务层锁（参考 `SessionService`） |
