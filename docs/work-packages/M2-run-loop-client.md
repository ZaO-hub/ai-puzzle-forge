# 工作包 M2 · 周目循环与结算 UI（Unity 客户端）

| 项 | 值 |
| --- | --- |
| 编号 | M2（阶段 B） |
| 角色 | Unity 客户端（玩法框架） |
| 依赖 | M1（SceneRuntime 接口）、`00-shared-contracts.md`（Run API / 事件）；M3 可 Mock 并行 |
| 下游 | 无（最终可玩循环） |
| 预估 | 3–4 人日 / 约 300–450k 开发 token |

> **M1 已交接（2026-12-21）**：SceneScript 运行时接口已冻结并移交，详见
> [`M1-to-M2-handoff.md`](M1-to-M2-handoff.md)。M2 使用 `SceneRuntime` + `SceneView` 组合；
> 通过 `SceneView.SetBottomActionButtonsVisible(false)` 隐藏 M1 本地提示/重开，
> 通过 `SceneView.SetNarrativeEndingEnabled(false)` 关闭 M1 自动结局弹层、
> 通过 `SceneView.SetInputEnabled(false)` 在 M2 弹层打开时锁住 M1 输入。

---

## 1. 目标

在 M1 的通用场景运行时之上，实现完整的 **Run（周目）循环**：

- 场景：`Menu`（开始/继续）→ `Day`（M1 场景）→ `DaySummary`（含非强制问卷）→ `CycleSummary`（第 5/10/15 天）→ `Ending`（4 结局）→ 可重开；
- 显示：周期/天数/灯油/难度档、结算分数、周期评分与难度曲线；
- 采集：把 M1 的 `SceneEvent` 汇总为 `metrics` 与埋点事件（`POST /v1/events`）；
- 支持 Mock API 先跑通，后接 M3 真实接口；
- 本地缓存 run_id 与当日脚本，支持恢复。

**不在范围**：场景渲染/规则（M1）、评分/难度/灯油/结局判定（M3 权威）、内容生成（M4）、美术/音效。

---

## 2. 依赖与接口

- **M1**：`SceneRuntime.Load(script)`、`OnEvent(SceneEvent)`、`Completed`、`Snapshot/Restore`；
  `SceneView` 的 `Initialize / SetInputEnabled / SetBottomActionButtonsVisible / SetNarrativeEndingEnabled`；完整清单见交接文档。
- **M3**：`00 §5` 的 Run API；字段名严格按契约。开发期用 `MockRunApi`（读本地 JSON 样例）。
- 入口场景：新建 `Assets/Scenes/Run.unity`，挂 `RunSceneBootstrap`（不要复用 `Night1.unity`，M1 保留它做单夜回归）。
- 层级：M2 的 HUD 用**独立 Canvas，`sortingOrder = 10`**，叠在 M1 场景 Canvas 之上；`RunSceneBootstrap` 创建 Camera/EventSystem（若不存在）。

---

## 3. 详细工作项（WBS）

### T1 · 数据模型与 API 客户端

- 新建 `Assets/Scripts/PuzzleForge/Run/RunModels.cs`：`RunState`、`DayPayload`、`DayMetrics`、`DayResult`、`CycleResult`、`EndingInfo`（字段见 00 §5，snake_case）。
- `IRunApi` 接口 + 两个实现：
  - `HttpRunApi`：复用 `PuzzleForgeClient` 的请求管线（X-API-Key、重试、超时）；
  - `MockRunApi`：读本地 `Resources/run_mock/*.json`，可配置模拟不同分数以触发 4 个结局。
- 验收：Mock 下能完整走通 15 天；两种实现可替换。

### T2 · 状态机与屏幕

- `RunController`（MonoBehaviour）：状态 `Menu / Day / DaySummary / CycleSummary / Ending`；
- 屏幕预制由代码构造（与 M1 一致，运行时创建，不依赖场景手工绑定）；
- `Menu`：显示"雾港灯塔 · 无尽守夜"、玩家当前周目（若有）、"开始守夜 / 继续守夜"；
- 顶栏 HUD：`第 X 天 · 第 Y 周期`、灯油（3 个灯油图标/数值）、当前难度档（可只显示"灯纹"弱化数字，内部仍用 tier）；
- 按钮：`提示`（由 M1 提供）、`放弃本夜`（带确认弹窗）、`退出/重开`。
- 验收：屏幕切换无残留；任何状态都能回到菜单（除 Day 中需先放弃）。

### T3 · 每日流程

1. `GET /v1/runs/{run_id}/days/{day}`（或 `POST /v1/runs` 创建）→ 拿 `DayPayload.script`；
2. 把 script 交给 M1 `SceneRuntime.Load`，记录 `day_started`（tier、script_id、template_id）；
3. 监听 M1 `SceneEvent` → 计数与埋点（见 T6）；
4. 场景 `Completed` 后：显示"本夜完成"弹层，可选问卷 3 键 + `跳过`，再按 `完成本夜`；
5. 组装 `metrics` 调 `POST /v1/runs/{run_id}/days/{day}/complete`（body 带 `survey`，可为 null）；
6. 根据响应显示 `DaySummary`；若 `cycle` 非空 → `CycleSummary`；若 `ending` 非空 → `Ending`；否则进入 `next.day`。
- **metrics 口径**（与 M3/契约一致）：
  - `duration_seconds`：从脚本加载完成到 `Completed` 的墙钟时间（秒，1 位小数）；
  - `puzzle_total = max(1, script.mechanisms.Length)`，`puzzle_solved = 已解机制数`；
  - `hint_levels_used = 用过的最高提示等级（0–3）`；
  - `wrong_attempts = 机关确认错误的次数总和`；
  - `item_interactions = item_used 事件次数`；
  - `investigations_total = script 中 kind=="inspect" 的热点数`，`investigations_done = 被点击过的 distinct inspect 热点数`；
  - `abandoned = 是否点"放弃本夜"`。
- 验收：完整走完一天后，服务端（Mock）能返回分数与 next。

### T4 · 达日/周期/结局 UI

- `DaySummary`：当日分数、五个分项（C/T/H/M/I）、灯油变化、`survey` 回显；
- `CycleSummary`（仅响应里 `cycle` 非空时）：5 天分数条、平均分、阈值 60、通过/未通过、难度曲线（`tier_curve`）、`summary_text`（服务端返回的点评，可为空）；
  - 通过 → "进入下个周期"；未通过 → 转入 `Ending`（响应里已带 ending）；
- `Ending`：`ending_id` 标题/正文（服务端返回 text）+ "重新开始"（`POST /v1/runs`）+ "返回菜单"；
- 结局画面不得依赖网络重算——直接用响应里的 `ending`。
- 验收：Mock 数据可分别触发 4 个结局（End1/2/3/4）。

### T5 · 灯油、放弃与边界

- 灯油从 `RunState.lives` 读取，每次 `/complete` 后刷新；
- `放弃本夜`：确认弹窗 → 调 `/complete`，`metrics.abandoned=true`、其余指标为 0，`survey=null`；
- 边界：`day` 不允许跳；`status=ended` 时禁止继续；重复点"完成"用幂等（M3 保证）；第 15→16 天没有周期总结（`cycle` 恒 null）。
- 验收：放弃后灯油 −1；灯油 0 时收到 ending。

### T6 · 埋点采集与上报

- 新建 `RunTelemetry`：把 `SceneEvent`/UI 行为转成 00 §7 的事件（`run_id`/`day`/`cycle` 自动填充）；
- 批量上报：复用现有 `TelemetryBuffer` 思路（每 15s 或 ≥20 条 flush，失败本地队列）；
- 必须覆盖：`run_started`、`day_started`、`hotspot_clicked`、`item_picked`、`item_used`、`mechanism_attempt`、`hint_opened`、`mechanism_solved`、`post_solve_investigation`（机制解出后点击任意热点的行为）、`survey_answered`（仅点击时）、`day_completed`、`cycle_summary_viewed`、`ending_triggered`；
- 验收：一天流程后 `/v1/events` 收到上述全部类型。

### T7 · 恢复与本地缓存

- `PlayerPrefs` 保存 `run_id`；启动时 `GET /v1/runs/{id}`：`active` → 继续；`ended` → 显示完结结局后清空；
- 当日脚本缓存：`Resources` 不可写 → 用 `Application.persistentDataPath` 存 `run_id/day/script`，断网可继续玩当前日，联网后提交；
- 验收：杀进程重开可恢复；断网当日后可补交。

### T8 · 回归

- 用 Mock：完整 15 天周目 → End4 路径（如需，Mock 可强制通过/失败）；各结局触发；`Night1.unity` 不回归；
- 文档：`unity/README.md` 增加"无尽守夜"启动与调试说明。

---

## 4. 交付物清单

| 文件 | 说明 |
| --- | --- |
| `Run/RunModels.cs` | API DTO |
| `Run/IRunApi.cs`、`Run/HttpRunApi.cs`、`Run/MockRunApi.cs` | API 抽象与实现 |
| `Run/RunController.cs` | 周目状态机 |
| `Run/RunHud.cs` | 顶栏/灯油/放弃/菜单 |
| `Run/DaySummaryView.cs`、`Run/CycleSummaryView.cs`、`Run/EndingView.cs`、`Run/RunMenuView.cs` | 屏幕 |
| `Run/RunTelemetry.cs` | 埋点映射与上报 |
| `Run/RunSceneBootstrap.cs` | 场景入口（Camera/EventSystem/Canvas 层级） |
| `Assets/Scenes/Run.unity` | 周目入口场景 |
| `Resources/run_mock/*.json` | Mock 数据 |
| `unity/README.md`（修改） | 运行说明 |

---

## 5. Definition of Done

- [ ] Unity 编译通过；`Run.unity` 可直接 Play（Mock 模式）
- [ ] 完整 15 天循环可跑通：日结算 → 周期总结（第 5/10/15 天）→ 无尽（第 16 天起无总结）→ 灯油 0 → End4
- [ ] 四种结局均可触发，Ending 画面取自响应 `ending`
- [ ] 非强制问卷：可跳过、可点击；`survey_answered` 仅点击时上报
- [ ] `day_completed`/`cycle_summary_viewed`/`ending_triggered` 等埋点事件全部发出
- [ ] 灯油、放弃、恢复、边界（重复结算/第15→16天）符合契约
- [ ] 接入 M3 真实接口后零改动（仅切换 `IRunApi` 实现）
- [ ] 提交说明引用 M2

---

## 6. 手动测试用例

1. 新开周目→第 1 天完成→第 2 天；2. 第 5 天未通过（Mock 分数低）→ End1；3. 通过 → 周期 2；4. 第 10 天未通过 → End2；5. 第 15 天未通过 → End3；6. 三周期通过→第 16 天无总结；7. 灯油 0 → End4；8. 放弃本夜；9. 中途杀进程恢复；10. 断网当前日补交。

---

## 7. 风险与注意事项

| 风险 | 对策 |
| --- | --- |
| 客户端与 M3 结算口径不一致 | 客户端只展示响应；不自行算分/判结局；metrics 口径写死在 T3 |
| 两层 Canvas 事件冲突 | M2 Canvas `sortingOrder=10`、独立 GraphicRaycaster；弹层打开时调 `SceneView.SetInputEnabled(false)` 关闭 M1 Canvas 输入，M2 Canvas 不受影响；M2 接管提示时调 `SceneView.SetBottomActionButtonsVisible(false)` 隐藏 M1 本地提示/重开 |
| 重复点击"完成" | 按钮加忙状态；服务端幂等兜底 |
| 问卷影响流程 | 问卷严格可选；默认 `survey=null`；不答不影响结算 |
| 断网/超时 | 当前日脚本本地缓存；结算失败重试 + 本地待提交队列；失败时提示"稍后重试"，不卡死 |
| 无限周目导致状态膨胀 | 只保留当前 run 的本地缓存；结束/开始新 run 清旧数据 |
