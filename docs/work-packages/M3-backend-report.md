# M3 · 后端 Run / 评分 / 自适应 / 结局实现报告

> **后续更新：** 服务端现在默认按天生成新脚本，Unity `Run.unity` 也默认接真实 API；见 [真实 API 按天生成报告](../../reports/puzzle-api-on-demand-report.md)。本文测试数字为 M3 当时结果。

| 项 | 值 |
| --- | --- |
| 日期 | 2026-12-21 |
| 对应工作包 | M3 · 后端 Run / 评分 / 自适应 / 结局 |
| 依赖 | `00-shared-contracts.md` §2–§5、§7；M5/M4 的 `night_scripts`（当前用 M1 样例脚本联调） |
| 下游 | M2 `HttpRunApi`、M4 脚本导入、M6 复用 |

## 1. 已实现内容

### 1.1 接口

| 方法 | 路径 | Scope | 状态 |
| --- | --- | --- | --- |
| POST | `/v1/runs` | `session:write` | 201，返回 Active Run（同 player 已有 active 则返回该 run） |
| GET | `/v1/runs/{run_id}` | `session:write` | 200，`RunState` |
| GET | `/v1/runs/{run_id}/days/{day}` | `session:write` | 200 `DayPayload`；day 不匹配 / run 已结束 409；无脚本 503 |
| POST | `/v1/runs/{run_id}/days/{day}/complete` | `session:write` | 200，结算；同一 `(run_id, day)` 幂等 |
| POST | `/v1/events` | `telemetry:write` | 扩展 `run_id / day / cycle` 入库 |
| GET | `/v1/analytics/overview` | `analytics:read` | 扩展 `runs_active / runs_ended / ending_distribution / cycle_pass_rate / avg_days_per_run` |
| GET | `/v1/analytics/runs/{run_id}` | `analytics:read` | 单周目 `days` 曲线、`cycle_scores`、`ending_id` |
| POST | `/v1/admin/night-scripts` | `admin` | 批量导入/更新 `SceneScript v1` |
| GET | `/v1/admin/night-scripts` | `admin` | 列表（admin 可见答案），支持 `tier / status` 过滤 |

错误码沿用统一信封：`409 conflict`、`404 not_found`、`422 validation_failed`、`503 upstream_unavailable`、`401 unauthorized`、`403 forbidden`。

### 1.2 核心文件

- `server/app/runs/scoring.py`
  - DayScore 公式与五个分项；
  - `update_skill_rating`（Elo，S 范围 800–1600）；
  - `compute_next_tier`（同周期 ±1 平滑、周期边界跳档、survey 修正、周期范围 clamp）；
  - `fog_next_tier`（第 16 天起雾潮）；
  - `ending_id_for`（0→end_1 … 3→end_4）；
  - `round_half_up` 实现四舍五入，避免 Python 银行家舍入。
- `server/app/runs/service.py`
  - `RunService`：创建/恢复、当日脚本选择、日结算、周期、灯油、结局、脚本导入/列表、单周目报告；
  - `runs / run_days / night_scripts / endings` 集合读写；
  - `run_days` `_id = "{run_id}_{day}"` 天然幂等键；
  - 默认结局文案兜底，同时写入 `endings` 集合。
- `server/app/routes/runs.py`、`server/app/routes/admin.py`、`server/app/routes/analytics.py`
- `server/app/schemas.py`：Run DTO、metrics 校验、NightScript 管理 DTO、事件扩展字段
- `server/app/analytics.py`：事件入库字段扩展与周目概览统计
- `server/app/cli.py`：新增 `seed-night-scripts`

### 1.3 数据模型

按 M3 文档建立：

- `runs`：`_id/run_…`、`player_id`、`status`、`ending_id`、`day`、`cycle`、`lives`、`skill_rating`、`tier`、`tier_curve`、`cycle_scores`、`cycles_passed`、`used_script_ids`、`fog_base_tier`、`pending_day/pending_script_id`、`created_at/updated_at/ended_at`
- `run_days`：`run_id/day/cycle/tier/script_id/metrics/components/score/survey/lives_before/lives_after/next_tier/completed_at`，并保存响应快照用于幂等重放
- `night_scripts`：`script_id/template_id/tier/cycle_min/cycle_max/script/status/source/model/created_at/updated_at`
- `endings`：`end_1..end_4` 的 `title/text/trigger_rule`

Mongo 索引已补充：`events(run_id)`、`runs(player_id, updated_at)`、`runs(status)`、`run_days(run_id, day)` unique、`night_scripts(tier, status)`。

### 1.4 RunState 口径说明

`RunState.cycle_scores` 返回**周期平均分数字数组**（例如 `[72.1]`），与 M2 Unity 的 `float[] cycle_scores` 对齐，保证切换到真实 M3 时无需改 M2 代码。

完整周期明细（每日分数、`tier_curve`、`passed`、`summary_text`）通过：

- `POST .../complete` 响应中的 `cycle` 字段；
- `GET /v1/analytics/runs/{run_id}` 的 `cycle_scores` 数组

返回。`runs` 文档内部仍保存完整周期对象。

## 2. 结算规则

最终采用共享契约原始权重：

```text
DayScore = 100 × (0.35×C + 0.25×T + 0.15×H + 0.15×M + 0.10×I)
```

- `C = puzzle_solved / max(1, puzzle_total)`
- `T = clamp(1 - max(0, duration - expected) / (2×expected), 0, 1)`
- `H = clamp(1 - 0.15×hint_levels_used, 0.3, 1)`
- `M = clamp(1 - 0.08×wrong_attempts, 0.3, 1)`
- `I = investigations_total == 0 ? 1 : investigations_done / investigations_total`
- `expected` 取 `night_scripts.script.estimated_seconds`，缺失/≤0 时回退 300
- 分数保留 1 位小数（四舍五入）
- `abandoned=true`：score=0，所有 components=0，灯油 −1
- DayScore < 50 或放弃：灯油 −1；灯油归 0 强制结束
- 周期 = 5 天；第 5/10/15 天结算周期平均分，≥60 通过；未通过强制结束
- 第 16 天起无周期总结，`cycle=null`；`tier` 按 `base_tier + floor((day-15)×0.2)` 雾潮递增，上限 6
- 结局 = 死亡时已通过周期数：0→end_1、1→end_2、2→end_3、3→end_4

指标校验：字段缺失按 0；负数、越界、`puzzle_solved > puzzle_total`、`investigations_done > investigations_total` 等返回 422 `validation_failed`。

## 3. 脚本选择与导入

### 3.1 选择顺序

1. `status=active`，按 tier 距离由近到远寻找尚未出现在 `used_script_ids` 的脚本；
2. 同一 tier 内优先 `cycle_min <= 当前周期 <= cycle_max`；
3. 再用最近 3 天的 template_id 与机制组合签名排序，优先换模板/换机制；
4. 脚本池耗尽后才回退复用；
5. 完全没有 active 脚本 → 503 `upstream_unavailable`。

同一天重复 `GET /days/{day}` 会复用 `pending_script_id`，不会因为 `used_script_ids` 变化而换脚本。

### 3.2 导入格式

支持两种 item：

```json
{
  "scripts": [
    { "schema_version": 1, "script_id": "ns_night1_v1", "tier": 1, "...": "SceneScript v1 完整字段" }
  ]
}
```

或带管理元数据的包装形式：

```json
{
  "scripts": [
    {
      "script": { "schema_version": 1, "script_id": "ns_night1_v1", "tier": 1 },
      "tier": 1,
      "cycle_min": 1,
      "cycle_max": 4,
      "status": "active",
      "source": "manual",
      "model": null
    }
  ]
}
```

未提供时默认 `cycle_min=1, cycle_max=4, status=active`。

### 3.3 CLI

```bash
cd server
python -m app.cli seed-night-scripts --dir ../unity/Assets/Resources/night_scripts
# 默认目录就是 ../unity/Assets/Resources/night_scripts
```

## 4. 最小周目 curl 示例

```bash
BASE=http://127.0.0.1:8077
ADMIN_KEY=<admin-key>
PLAYER_KEY=<unity-key>

# 1. 导入样例脚本（admin）
curl -s -X POST "$BASE/v1/admin/night-scripts" \
  -H "X-API-Key: $ADMIN_KEY" -H "Content-Type: application/json" \
  -d "{\"scripts\":[$(cat ../unity/Assets/Resources/night_scripts/night1.json),$(cat ../unity/Assets/Resources/night_scripts/example_multirooms.json)]}"

# 2. 创建周目
RUN=$(curl -s -X POST "$BASE/v1/runs" \
  -H "X-API-Key: $PLAYER_KEY" -H "Content-Type: application/json" \
  -d '{"player_id":"player-local"}')
RUN_ID=$(echo "$RUN" | python -c "import sys,json; print(json.load(sys.stdin)['run_id'])")

# 3. 取第 1 天脚本
curl -s "$BASE/v1/runs/$RUN_ID/days/1" -H "X-API-Key: $PLAYER_KEY"

# 4. 第 1 天结算
curl -s -X POST "$BASE/v1/runs/$RUN_ID/days/1/complete" \
  -H "X-API-Key: $PLAYER_KEY" -H "Content-Type: application/json" \
  -d '{"metrics":{"duration_seconds":280,"puzzle_total":1,"puzzle_solved":1,"hint_levels_used":0,"wrong_attempts":0,"item_interactions":2,"investigations_total":4,"investigations_done":3,"abandoned":false},"survey":"ok"}'
```

循环把 `days/1` 替换为当前 `RunState.day`、把 metrics 换成当天真实汇总即可跑完整周目；`complete` 响应返回 `day_result / cycle / ending / next`。

## 5. 测试

新增：

- `server/tests/test_runs_scoring.py`：评分/速度/提示/失误/调查/四舍五入/周期/难度档/Elo/雾潮/结局映射
- `server/tests/test_runs.py`：
  - admin 脚本导入、更新、列表、过滤、权限与非法脚本拒绝
  - 创建/恢复、重复 `POST /v1/runs` 返回同一 active run、取日脚本、tier fallback
  - 结算评分、灯油、问卷、幂等、day 冲突、metrics 校验
  - 放弃本夜与 End1
  - 周期通过、第 16 天无周期总结
  - End2 / End3 / End4 三条周期失败/灯油耗尽路径
  - 难度自适应与 tier 更新
  - 事件 `run_id/day/cycle` 入库
  - 概览周目统计与单周目曲线
  - 无内容 503

运行：

```bash
cd server
python -m pytest -q
```

当前结果：**88 passed**（基线 64 + M3 新增 24）。

## 6. 已知限制

- 正式关卡内容仍待 M5（模板/数值/结局文案）与 M4（SceneScript 生成/校验）产出；当前联调使用 M1 的两个样例脚本；
- `HttpRunApi` 与 M2 的契约字段已对齐，但真实 Unity + 真实后端端到端联调尚未在本次内完成（Unity 编辑器可手动切换 `Use Mock = false` 联调）；
- Mongo 路径只通过 Store 抽象实现并补了索引定义，CI 当前使用 memory backend，未在本次跑真实 Mongo 实例；
- 内容库为空时返回 503，需要先通过 `/v1/admin/night-scripts` 或 `seed-night-scripts` 导入；
- 评分仍采用 P1 客户端提交 metrics 的信任模型，服务端按契约校验与计算；P2 可改为 `/solve` 权威重算。

## 7. 提交

```text
feat(M3): server-authoritative runs, scoring, adaptive tier and endings
```
