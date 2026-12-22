# 00 · 共享契约（Shared Contracts）

> 所有工作包共用的权威定义。改契约必须 bump `schema_version` 并通知全部工作区。
> 版本：v1（本轮扩展）。

---

## 1. 术语

| 术语 | 含义 |
| --- | --- |
| **Run（周目）** | 一次完整游玩，从第 1 天开始，直到死亡/结局 |
| **Day（夜）** | 一天 = 一组可交互场景（1–3 个房间）+ 若干机制，完成或放弃后结算 |
| **Cycle（周期）** | 固定 5 天；第 5/10/15 天结束时结算周期评分 |
| **Tier（难度档）** | 1–6；决定房间数、谜题链、步骤、热点、干扰项 |
| **Lives（灯油）** | 生命值，初始 3 格 |
| **DayScore** | 当日表现评分 0–100（见 §3） |
| **CycleScore** | 5 天 DayScore 的平均；≥60 通过 |
| **Survey** | 每夜结束后的**非强制**一键反馈（easy / ok / hard） |
| **Investigation** | 解谜成功后继续观察/点击场景的行为 |
| **Template** | 人工设计的房间/机关骨架（热点槽位 + 解法骨架 + 变量域） |
| **SceneScript** | 由模板 + AI 填槽（或人工）得到的可运行时脚本（§6） |
| **Solver** | 校验 SceneScript 是否可解、答案唯一、无死锁的校验器 |
| **Sandbox** | 独立实验环境（M6），不影响正式周目 |

---

## 2. 规则快照（已确认）

- 周期 = 5 天；`CycleScore = mean(DayScore[day 1..5])`；**≥ 60 通过**。
- 灯油初始 3；`DayScore < 50` 或 `abandon` → 灯油 −1；灯油 = 0 → 强制结束。
- 周期未通过 → 强制结束（视为灯油清零）。
- **结局 = 死亡时已通过周期数**：

| 已通过周期数 | 结局 |
| --- | --- |
| 0 | end_1 《灯灭》 |
| 1 | end_2 《回声》 |
| 2 | end_3 《雾潮》 |
| 3 | end_4 《长明》（真结局） |

- 第 1–15 天有周期总结；**第 16 天起无总结**，难度按最后曲线 + “雾潮”缓慢加难（§4），灯油归零 → end_4。
- Survey 非强制；玩家不答不影响流程。
- 问卷只做**修正**，行为信号为主：`{easy:+1, ok:0, hard:-1}`，与行为目标档位合成后 clamp。

---

## 3. 评分公式

```
DayScore = 100 × (0.35×C + 0.25×T + 0.15×H + 0.15×M + 0.10×I)

C (completion) = puzzle_solved / max(1, puzzle_total)                  # 0..1
T (speed)      = clamp(1 - max(0, duration - expected) / (2×expected), 0, 1)
H (hint)       = clamp(1 - 0.15 × hint_levels_used, 0.3, 1)
M (mistake)    = clamp(1 - 0.08 × wrong_attempts, 0.3, 1)
I (investig.)  = investigations_total == 0 ? 1 : investigations_done / investigations_total
```

- 结果保留 1 位小数：`round(score, 1)`。
- `expected` 取自 SceneScript 的 `estimated_seconds`。

---

## 4. 难度自适应（服务端权威）

- 隐藏能力值 `S`（初始 1200），范围 `[800, 1600]`。
- 档位 → Elo 难度：`D(tier) = 1000 + (tier - 1) × 100`（tier1=1000 … tier6=1500）。
- 预期表现：`E = 1 / (1 + 10^((D - S) / 400))`。
- 更新：`S ← clamp(S + 32 × (DayScore/100 - E), 800, 1600)`（在当日结算后）。
- 目标档位：`target_tier = nearest_tier(S - 147)`，四舍五入到最近档位。
- 周期档位范围：周期 1 = 1–3，周期 2 = 2–4，周期 3 = 3–5，第 16 天起 = 4–6。
- 平滑：同周期内每天最多升降 1 档（`clamp(target, current-1, current+1)`）；跨周期边界可跳到新周期范围。
- Survey 修正：`next = current + sign(survey)` 仅当玩家作答（easy=+1, ok=0, hard=-1），再与行为目标档位取中（`round((behaviour + survey) / 2)` 后再 clamp）。
- 第 1 天固定 `tier = 1`（教学）。
- **第 16 天起（雾潮）**：无周期总结；`tier(day) = min(6, base_tier + floor((day - 15) × 0.2))`，其中 `base_tier = tier(day 15)`。不再按能力值调整（冻结最后曲线）。
- 所有计算写入 `runs.skill_rating / tier_curve`，可复算、可测试。

---

## 5. Run / 结算 API 契约（M3 实现，M2 消费）

鉴权复用现有 scope：Run 接口用 `session:write`，事件用 `telemetry:write`，统计用 `analytics:read`。
统一错误信封不变。字段全部 `snake_case`。

### 5.1 创建 / 恢复

`POST /v1/runs`，body：`{"player_id":"player-local"}` → 201 `RunState`

`GET /v1/runs/{run_id}` → 200 `RunState`（404 不存在）

```json
{
  "run_id": "run_abc",
  "player_id": "player-local",
  "status": "active",
  "ending_id": null,
  "day": 1,
  "cycle": 1,
  "lives": 3,
  "tier": 1,
  "skill_rating": 1200.0,
  "cycle_scores": [],
  "tier_curve": [1],
  "created_at": "2026-12-21T10:00:00Z",
  "updated_at": "2026-12-21T10:00:00Z"
}
```

`status ∈ {active, ended}`；`ending_id ∈ {null, end_1, end_2, end_3, end_4}`。

> `cycle_scores` 为已结算周期的平均分数组（数字），例如 `[72.1]`，与 M2 `RunState.cycle_scores` 对齐。
> 完整周期明细（5 天分数、`tier_curve`、`passed`、`summary_text`）在 `/complete` 的 `cycle` 字段与
> `GET /v1/analytics/runs/{run_id}` 中返回。

### 5.2 取当日内容

`GET /v1/runs/{run_id}/days/{day}` → 200 `DayPayload`；day 必须等于 `RunState.day`（否则 409）。

```json
{
  "run_id": "run_abc",
  "day": 1,
  "cycle": 1,
  "tier": 1,
  "script": { "...SceneScript v1（含 answers，P1 客户端本地校验）..." },
  "already_completed": false
}
```

> **P1 安全取舍**：脚本含答案，客户端本地判定（单人游戏）；P2 可改为服务端 `/solve`。
> M3 负责把 `night_scripts` 中的脚本按 (day, tier) 选出并返回；`narrative` 在 script 内。

### 5.3 当日结算

`POST /v1/runs/{run_id}/days/{day}/complete`，幂等（同一 `(run_id, day)` 重复调用返回同一结果）。

```json
{
  "metrics": {
    "duration_seconds": 312.0,
    "puzzle_total": 1,
    "puzzle_solved": 1,
    "hint_levels_used": 1,
    "wrong_attempts": 2,
    "item_interactions": 5,
    "investigations_total": 3,
    "investigations_done": 2,
    "abandoned": false
  },
  "survey": "ok"
}
```

`survey ∈ {null, "easy", "ok", "hard"}`（可省略）。

响应：

```json
{
  "day_result": {
    "day": 1,
    "score": 78.4,
    "components": {"completion": 1.0, "speed": 0.82, "hint": 0.85, "mistake": 0.84, "investigation": 0.67},
    "lives_before": 3,
    "lives_after": 3,
    "lives_delta": 0,
    "tier": 1,
    "next_tier": 2,
    "survey": "ok"
  },
  "cycle": null,
  "ending": null,
  "next": {"day": 2, "cycle": 1}
}
```

- `cycle` 非空仅在第 5/10/15 天结束：`{"cycle":1,"scores":[...],"average":72.1,"threshold":60,"passed":true,"tier_curve":[1,2,2,3,3],"summary_text":"..."}`；`summary_text` 可选（服务端点评，M2 仅展示，可为空/省略）。
- `ending` 非空时（周期未通过 / 灯油归零）：`{"ending_id":"end_1","title":"灯灭","text":"...","cycles_passed":0,"day":5}`；此时 `next = null`、`run.status = ended`。
- 第 16 天起 `cycle` 恒为 `null`。
- `abandon`：客户端调用 `POST .../complete` 时置 `metrics.abandoned=true` 且 `puzzle_solved=0` 等；服务端按 `DayScore=0`、灯油 −1 处理（或由 M2 直接调 `/abandon`，两者等价）。**M3 需实现该幂等语义**。
- 无需单独 `/abandon` 接口时，客户端可复用 `/complete`。
- **metrics 口径**（M2 负责汇总，M3 负责校验）：
  - `duration_seconds`：从当日脚本加载完成到 `goals` 完成（秒）；
  - `puzzle_total = max(1, script.mechanisms.Length)`；`puzzle_solved` = 已解机制数；
  - `hint_levels_used` = 用过的最高提示等级（0–3）；
  - `wrong_attempts` = 机关确认错误次数总和；
  - `item_interactions` = `item_used` 事件次数；
  - `investigations_total` = 脚本中 `kind=="inspect"` 的热点数；`investigations_done` = 被点击过的不同 inspect 热点数（total=0 时 I=1）；
  - `abandoned` = 是否主动放弃本夜。

### 5.4 埋点与统计

- `POST /v1/events`：现有接口扩展可选字段 `run_id`、`day`、`cycle`；事件名见 §7。
- `GET /v1/analytics/overview`：增加 `runs_active`、`runs_ended`、`ending_distribution {end_1..end_4}`、`cycle_pass_rate`。
- `GET /v1/analytics/runs/{run_id}`：单周目曲线（day、score、tier、lives、survey）。
- 管理侧（`admin`）：`POST /v1/admin/night-scripts` 批量导入脚本；`GET /v1/admin/night-scripts`。

---

## 6. SceneScript v1（M1 运行时 / M2 消费 / M4 产出 / M5 模板）

字段 `snake_case`，`JsonUtility` 友好（无 Dictionary、无多态，用数组与字符串）。

```json
{
  "schema_version": 1,
  "script_id": "ns_night1_v1",
  "template_id": "lighthouse_hall_v1",
  "title": "熄灭的灯",
  "cycle": 1,
  "day": 1,
  "tier": 1,
  "theme": "mist-harbor",
  "estimated_seconds": 300,
  "rooms": [
    {
      "id": "hall",
      "name": "灯塔门厅",
      "background": "lighthouse_hall",
      "hotspots": [
        {
          "id": "crowbar",
          "label": "撬棍",
          "kind": "pickup",
          "rect": [0.14, 0.70, 0.06, 0.20],
          "visual": {"shape": "rect", "color": "#8A97A6", "rotation": 18},
          "requires": [],
          "forbids": ["crowbar_taken"],
          "effects": [
            {"op": "give_item", "item": "crowbar"},
            {"op": "set_flag", "flag": "crowbar_taken"},
            {"op": "message", "text": "你从墙角捡起一根撬棍。"}
          ]
        },
        {
          "id": "toolbox",
          "label": "工具箱",
          "kind": "use_target",
          "rect": [0.75, 0.66, 0.12, 0.13],
          "message": "工具箱被锈死了，得找东西撬开。",
          "reject_message": "工具箱被锈死了，得找东西撬开。",
          "rules": [
            {
              "requires": [],
              "forbids": ["toolbox_open"],
              "accepts": ["crowbar"],
              "effects": [
                {"op": "consume_item", "item": "crowbar"},
                {"op": "give_item", "item": "screwdriver"},
                {"op": "give_item", "item": "matches"},
                {"op": "set_flag", "flag": "toolbox_open"},
                {"op": "message", "text": "你撬开了工具箱：一把螺丝刀，一盒火柴。"}
              ]
            },
            {
              "requires": ["toolbox_open"],
              "forbids": [],
              "accepts": [],
              "effects": [{"op": "message", "text": "工具箱里已经空了。"}]
            }
          ]
        },
        {
          "id": "drawer",
          "label": "抽屉",
          "kind": "mechanism",
          "mechanism_id": "drawer_lock",
          "rect": [0.70, 0.52, 0.14, 0.14],
          "requires": [],
          "forbids": ["drawer_open"]
        }
      ]
    }
  ],
  "items": [
    {"id": "crowbar", "label": "撬棍", "glyph": "撬", "description": "一根铁撬棍，能撬开箱子或松动的钉子。"}
  ],
  "mechanisms": [
    {
      "id": "drawer_lock",
      "type": "symbol_lock",
      "params": {"slots": 3, "symbols": ["○", "△", "□", "◇"]},
      "answer": ["△", "○", "□"],
      "reward": {"flags": ["drawer_open"], "items": ["kerosene"], "message": "符号对上了，抽屉滑开。"},
      "reject_message": "锁没有动，符号顺序不对。"
    }
  ],
  "goals": ["lamp_lit", "lantern_placed"],
  "narrative": {
    "intro": "雾港。十月。……",
    "outro": "灯亮了。",
    "memory": "老秦的日志（第 1 页）……",
    "hints": ["墙角那根锈铁条，也许能撬开什么东西。", "...", "..."]
  },
  "meta": {"step_count": 6, "room_count": 1, "hotspot_count": 9, "distractor_count": 1, "source": "template", "model": null}
}
```

### 6.1 字段规则

| 对象 | 字段 | 说明 |
| --- | --- | --- |
| SceneScript | `schema_version` | 必须为 1 |
| | `clues[]` | 本夜可收集的线索卡：`{id,title,text,source,mechanism_id}`；`title/text/source` 来自模板 `clue_slots` 或手工脚本，`mechanism_id` 必须指向需要该线索的机关；运行时收集到 `SceneState.clues`，由手记查看 |
| | `goals` | 全部置位即当日完成（effects 里 `set_flag` 置位） |
| | `estimated_seconds` | 供 DayScore 的 T 组件用 |
| Room | `background` | 枚举：`lighthouse_hall` / `tool_room` / `tide_room` / `stairwell` / `power_room` / `signal_room`（M1 实现；可扩展） |
| Hotspot | `kind` | `pickup` / `use_target` / `mechanism` / `inspect` / `goal` |
| | `rect` | 归一化 `[x, y, w, h]`，原点**左上**，x 向右、y 向下，基于 1920×1080 场景区（0..1） |
| | `requires` / `forbids` | 可见性条件（requires 全部为真且 forbids 全部为假才显示/可点） |
| | `visual` | 可选：`{shape:"rect|circle|glyph|glow", color:"#RRGGBB(AA)", rotation, glyph, glyph_size}`，缺省由 M1 渲染默认形状；也可用 `parts[]` 做多部件程序化造型（见下） |
| | `rules` | 仅 `use_target`：按顺序匹配第一条 `requires/forbids/accepts` 全部满足的规则；无匹配时：有选中道具→`reject_message`，无选中道具→`message` |
| | `visual.parts[]` | 可选扩展，单热点多部件程序化造型。字段：`shape`（`rect/circle/glyph/glow`）、`color`、`rotation`、`glyph`、`glyph_size`、`offset:[x,y]`、`size:[w,h]`。`offset/size` 为 1920×1080 参考像素，相对热点 `rect` 中心；数组顺序即绘制顺序（后者在上）。`parts` 非空时忽略顶层 `shape/color/rotation/glyph`，不写 `parts` 的旧脚本行为不变 |
| Mechanism | `type` | `symbol_lock` / `switch_sequence` / `slider` / `mirror_light` |
| | `params` | 见 §6.3 |
| | `answer` | 仅服务端存储/本地开发用；`type=slider` 时为数值字符串；`type=mirror_light` 时为按 `params.mirrors` 顺序的 `"/"`/`"\\"` 数组 |
| | `clue` | 可选，`string[]`；生成器为符号/开关/滑块派生的“图例+编码/相对刻度”线索，由机关面板展示；`mirror_light` 不需要文本线索 |
| | `layout_id` | 可选，`string`；来自 `layout_bank` 的选中布局 id（如 `t1_a`），用于生成分布统计和调试 |
| | `reward` | 成功后应用：`{flags:[], items:[], message:"..."}` |

### 6.2 effects 操作集（M1 实现）

| op | 参数 | 语义 |
| --- | --- | --- |
| `give_item` | `item` | 放入物品栏（去重） |
| `consume_item` | `item` | 从物品栏移除 |
| `consume_selected` | — | 移除当前选中道具 |
| `set_flag` / `clear_flag` | `flag` | 设置/清除状态位 |
| `message` | `text` | 显示状态栏文本 |
| `add_clue` | `clue` | 把 `clues[]` 中对应线索加入本夜手记（去重） |

（`flag` 使用小写 snake_case；`item` 必须存在于 `items`。）

### 6.3 机制参数

| type | params | answer | 交互 |
| --- | --- | --- | --- |
| `symbol_lock` | `{"slots":3, "symbols":["○","△","□","◇"]}` | 符号数组，长度 slots | 点击每位循环切换，确认/取消 |
| `switch_sequence` | `{"switches":[{"id":"a","label":"红"},...],"length":3}` | 开关 id 顺序数组 | 依次扳动，错误复位 |
| `slider` | `{"min":0,"max":6,"step":1,"label":"刻度","unit":""}` | 目标数值字符串 | 拖动/点击加减，确认 |
| `mirror_light` | `{"cols":5,"rows":5,"start":{"row":0,"col":0,"dir":"E"},"target":{"row":0,"col":4},"mirrors":[{"id":"m1","row":0,"col":1,"label":"镜 1"}]}` | 按 `mirrors` 顺序的 `/` 或 `\\` 数组 | 点击镜片在 `/` 与 `\\` 间旋转；光束实时预览；确认提交 |

`mirror_light` 的 `start.dir` 为 `N/E/S/W`；答案必须让光束从 `start` 进入网格并到达 `target`。校验器（Python/C#）都要求布局有唯一解。

### 6.4 解法与校验（M4/M5 使用）

- `meta.step_count` 与模板的 `solution_skeleton` 对应，必须等于实际必需操作步数（允许 ±0）。
- 校验器以 `answer` 参与 BFS：状态 = (flags, inventory)；动作 = 可见 hotpot 的 pick/use + 已解机制；验证 `goals` 可达、所有奖励可得、无孤立必需项。
- 泄题检查：`narrative.intro` 与 `narrative.hints[0..1]` 不得出现答案字符串；`hints[2]` 可给一半。
- 线索完整性：每张线索卡必须有 `mechanism_id`、必须由某个 `add_clue` 效果交付；不能被任何机关使用的线索卡、与机关面板 `clue` 重复的线索卡都视为校验错误。
- 唯一性由模板保证（答案单值），校验器检查 clue/hint 与 answer 的一致性（警告级）。

---

## 7. 埋点事件字典（`POST /v1/events`）

事件在已有结构上追加可选 `run_id`、`day`、`cycle`。`payload` 为自由对象。

| name | payload 关键字段 |
| --- | --- |
| `run_started` | `player_id` |
| `day_started` | `tier`, `script_id`, `template_id` |
| `hotspot_clicked` | `room_id`, `hotspot_id`, `kind`, `selected_item` |
| `item_picked` | `item_id`, `hotspot_id` |
| `item_used` | `item_id`, `hotspot_id`, `accepted` |
| `mechanism_attempt` | `mechanism_id`, `type`, `correct`, `attempt_no` |
| `hint_opened` | `level`（1–3） |
| `mechanism_solved` | `mechanism_id`, `type`, `duration_seconds`, `hints_used`, `wrong_attempts` |
| `post_solve_investigation` | `after_mechanism_id`, `hotspot_id`, `seconds_on_hotspot` |
| `survey_answered` | `value`（easy/ok/hard）—— 仅玩家点击时上报 |
| `day_completed` | `score`, `duration_seconds`, `lives_after`, `tier` |
| `cycle_summary_viewed` | `cycle`, `average`, `passed` |
| `ending_triggered` | `ending_id`, `cycles_passed`, `day` |

> 评分由服务端根据 `/complete` 的 `metrics` 计算，**不依赖事件**；事件用于分析、热力图、调试。

---

## 8. Unity 运行时事件与状态（M1 → M2）

M1 的 `SceneRuntime` 暴露：

```csharp
public class SceneEvent {
    public string type;        // hotspot_clicked / item_picked / item_used / mechanism_attempt / mechanism_solved / hint_opened / day_completed
    public string hotspot_id;
    public string item_id;
    public string mechanism_id;
    public bool correct;
    public int value;          // hint level / attempt no
    public float seconds;      // 可选：本次交互耗时
}
public class SceneState {
    public string[] flags;
    public string[] inventory;
    public string selected_item;
    public string[] solved_mechanisms;
    public string[] clues;          // 可选扩展：已收集线索 id
}
```

- `SceneRuntime` 提供：`Load(SceneScript)`、`event Action<SceneEvent> OnEvent`、`SceneState Snapshot()`、`void Restore(SceneState)`、`void Reset()`、`bool Completed`、`string[] PendingHints`。
- M1 当前实现还提供（非破坏性扩展，M2 可选）：`OnScriptLoaded`、`OnStateChanged`、`RequestHint()`、`Interact(hotspotId)`、`SubmitMechanism(id, answer)`；
  `SceneView` 提供 `SetInputEnabled(bool)`、`SetBottomActionButtonsVisible(bool)` 与 `SetNarrativeEndingEnabled(bool)`。
- 详细接口、事件→埋点映射、metrics 口径与集成示例见 [`M1-to-M2-handoff.md`](M1-to-M2-handoff.md)。
- M2 负责把 SceneEvent 映射为 §7 的 `POST /v1/events` 批量上报，并负责每日 `metrics` 汇总。
- M1 不负责 run/cycle/lives/ending；M2 不负责场景渲染与规则求值。

---

## 9. 变更控制

- 字段只增不改；破坏性改动 bump `schema_version` 并在 README 写变更记录。
- 新机制类型：先在 §6.3 加表，再由 M1 实现、M4 校验、M5 造模板。
- 新事件：在 §7 加行，M2 上报、M3 入库。
- 所有模块的字段名以此文件为准；实现中若有偏差，以本文件为最终契约。

---

## 10. TemplateSpec v1（M5 产出，M4 消费）

> 完整格式与示例见 [`M5-content-balance.md`](M5-content-balance.md) §3。本节只固定跨包要点：

- 顶层：`schema_version=1`、`template_id`、`display_name`、`room{id,name,background}`、`tier_range`、`cycle_range`、`item_roles[]`、`variable_slots{}`、`hotspot_slots[]`、`mechanism_slots[]`、`item_graph{}`、`solution_skeleton[]`、`narrative_slots{}`、`distractor_pool[]`、`tier_params{}`；可选 `clue_slots[]` 定义线索卡（`slot`、`from_mechanism`+`part` 或 `text_ref/text`、`title/title_ref`、`source/source_ref`）。
- 顶层可选扩展：`theme`、`estimated_seconds`、`facts_refs[]`（M4 读取，用于脚本主题/预计时间/叙事事实约束）。
- `variable_slots` 的值为：静态域数组（如 `symbols.set: ["○","△","□","◇"]`），或待填槽位描述符：
  - `{"type":"text","max_len":n,"default":"..."}`（也可用 `choices`）；
  - `{"type":"enum","choices":[...]}`；
  - `{"type":"integer","min":a,"max":b}`；
  - `{"type":"sequence","length":n,"unique":true,"domain":[...]}` 或 `"subset_of":"symbols.set"`。
- `item_roles[]`：`{role, label_choices[], glyph_choices[], description}`；fills 的 `items.<role>` 必须来自 `label_choices`。
- `hotspot_slots[]` 使用声明式字段生成 effect 链：`slot/kind/rect/visual/requires/forbids/item/flag/goal/accepts/gives/consume/message_ref/reject_message_ref/success_message_ref/rules[]`；`kind=mechanism` 用 `mechanism` 引用 `mechanism_slots[].slot`。`goal` 字段生成 `set_flag` 并加入脚本 `goals`，模板不写自由 effect 代码。热点可加 `clue` 引用 `clue_slots[].slot`，composer 会生成 `add_clue` effect（仅 pickup/inspect/goal）。
- `mechanism_slots[]`：`slot/type/params/answer_ref` 或 `fixed_answer` /`reward{flags,items,message_ref}/reject_message_ref`；`show_clue=false` 可隐藏机关面板里的派生线索（改由手记卡提供）；`params` 中以 `_ref` 结尾的键由 M4 用 fills/静态域展开（如 `symbols_ref` → `symbols`）；`answer_ref` 指向 fills 槽位，`fixed_answer` 用于手工固定的机关解（如单个 `mirror_light` 布局）。`layout_bank` 用于多布局机关：`{selector_ref, tiers:{"1":[{layout_id,params,answer}...]}}`；composer 按当前 tier 选组、按 selector 轮转，并要求每个 tier 在范围内至少有一套布局，每套布局都由 mirror 求解器校验唯一解。选中的布局 id 会写入机关 `layout_id`。生成批处理默认按每组布局数自动铺满（例如 `count=1` 也会为 lighthouse tier 生成 4 个变体），并可在生成报告中看到 `layout_ids` 分布；`fill_layout_bank=False` 可关闭该自动铺满。
- 槽位引用约定：`*_ref`（如 `answer_ref`、`gives`、`accepts`）指向 `variable_slots` 或 `item_roles` 的 key；`slot` 名在模板内唯一。
- M4 composer 只消费 `TemplateSpec` + `fills`，合成 SceneScript v1；**不得**在模板里内嵌 effect 自由代码。
- 模板必须通过 M4 的模板自检（无死锁、引用完整、`solution_skeleton` 与 `goals` 对齐）。
- 修改 `TemplateSpec` 字段需 M4/M5 双方确认并 bump 版本号。
