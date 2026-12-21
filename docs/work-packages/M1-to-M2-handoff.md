# M1 → M2 交接：SceneScript 运行时 v1

| 项 | 值 |
| --- | --- |
| 交接日期 | 2026-12-21 |
| M1 状态 | 已验收通过；运行时接口冻结 |
| 接收方 | M2（周目循环与 UI） |
| 上游契约 | [`00-shared-contracts.md`](00-shared-contracts.md) §6 / §8 |
| 验收日志 | `unity/Logs/m1-handoff-*.log` |

M1 交付的是**数据驱动的 SceneScript 执行层**（规则、状态、事件、渲染视图）。
M2 负责周目、日/周期结算、灯油、结局、问卷、埋点上报和本地缓存；M1 不实现这些业务。

---

## 1. M2 接入方式

M2 的 `RunSceneBootstrap` 不要复用 `Night1.unity`。建议直接组合 `SceneRuntime` + `SceneView`：

```csharp
using PuzzleForge.Night;

// DayPayload.script 已经是 SceneScript v1；若只有 JSON，用 SceneScriptLoader.LoadFromJson。
SceneScript script = payload.script;

_runtime = new SceneRuntime();
_runtime.OnEvent += OnSceneEvent;            // 采集 metrics / 埋点
_runtime.Load(script);

_view = gameObject.AddComponent<SceneView>();
_view.Initialize(_runtime, script);            // 构建 M1 场景 Canvas
_view.SetBottomActionButtonsVisible(false);    // M2 自己接管提示/放弃，隐藏 M1 本地提示/重开
_view.SetNarrativeEndingEnabled(false);        // M2 用自己的 DaySummary，不让 M1 自动弹记忆/结局
```

换日时只调用一次：

```csharp
_runtime.Load(nextDayScript); // 重置状态；SceneView 监听 OnScriptLoaded 自动重建
```

恢复存档时：

```csharp
_runtime.Restore(savedSceneState); // 视图监听 OnStateChanged 自动刷新
```

弹层打开时关闭 M1 输入：

```csharp
_view.SetInputEnabled(false); // 关闭 M1 Canvas 的 GraphicRaycaster；M2 自己的 Canvas 不受影响
_view.SetInputEnabled(true);
```

> `SetInputEnabled`、`SetBottomActionButtonsVisible` 与 `SetNarrativeEndingEnabled` 是
> **SceneView 级**接口，不是 `SceneRuntime` 接口。它们的状态会跨 `SceneRuntime.Load` 造成的视图重建保持。

---

## 2. 公共接口清单

### 2.1 SceneScript 数据与加载

- `SceneScriptModels.cs`：`SceneScript / Room / Hotspot / Rule / Effect / ItemModel / Mechanism /
  Narrative / MetaModel / VisualModel / VisualPart`，字段名与 JSON 一致（snake_case）。
- `SceneScriptLoader.LoadFromJson(string)`：解析并校验 `schema_version == 1`。
- `SceneScriptLoader.LoadFromResources("night_scripts/night1")`：单夜入口使用。
- `SceneScriptLoader.LoadFromFile(path)`：编辑器/测试使用。
- `SceneScriptValidator.Validate(script)`：M2 可选；返回 errors/warnings 报告，不抛异常。

### 2.2 SceneRuntime（纯 C#，无 Unity 场景依赖）

| 接口 | 说明 |
| --- | --- |
| `Load(SceneScript)` | 替换脚本并清空状态；触发 `OnScriptLoaded`，随后触发 `OnStateChanged` |
| `Reset()` | 清空当前脚本进度（脚本保留） |
| `Snapshot()` / `Restore(SceneState)` | 保存/恢复 `flags / inventory / selected_item / solved_mechanisms` |
| `Completed` | 当前 `goals` 全部置位后为 true，只触发一次 `day_completed` |
| `OnEvent` | `Action<SceneEvent>`，事件流见 §3 |
| `OnScriptLoaded` | C# 扩展事件；`SceneView` 用它重建 UI |
| `OnStateChanged` | C# 扩展事件；外部调用 `Load / Reset / Restore` 后用于同步 UI |
| `RequestHint()` | 返回下一条提示文本并触发 `hint_opened`；无提示时返回 null |
| `HintsUsed` / `HintsTotal` / `PendingHints` | 提示进度与剩余提示 |
| `Interact(hotspotId)` | 与真实点击等价的规则执行入口，返回 `SceneInteractionResult` |
| `SubmitMechanism(id, answer)` | 校验并提交机关答案，返回 `SceneSubmitResult` |
| `IsHotspotVisible / HasFlag / HasItem / IsMechanismSolved` | 状态查询 |
| `FindHotspot / GetMechanism / GetItemModel` | 按 id 查脚本对象（M2 做热点 `kind/room_id` 映射用） |

`SceneInteractionResult`：`Handled / MechanismOpened / Mechanism / Message / CompletedNow`。
`SceneSubmitResult`：`Correct / Message / CompletedNow`。

### 2.3 SceneView 与单夜入口

- `SceneView.Initialize(runtime, script)`：创建 `NightCanvas`（`sortingOrder = 0`）、房间、
  热点、物品栏、消息栏、提示和叙事弹层；缺 Camera/EventSystem 时才创建它们。
- `SceneView.Runtime`：当前运行时。
- `SceneView.SetInputEnabled(bool)`：关闭/开启 M1 的全部指针输入（通过禁用 Canvas 的
  `GraphicRaycaster`）。M2 打开 DaySummary/CycleSummary/Ending 等弹层时调用。
- `SceneView.SetBottomActionButtonsVisible(bool)`：隐藏/显示 M1 底部栏自带的「提示」「重开」。
  M2 自己提供顶栏和「放弃本夜」时建议隐藏，避免本地重开只重置场景状态、绕过 RunController。
- `SceneView.SetNarrativeEndingEnabled(bool)`：默认 true；M2 要在 `Completed` 后显示自己的
  DaySummary 时设为 false，禁止 M1 自动弹 memory/outro 全屏层。脚本 narrative 仍可从
  `runtime.Script.narrative` 读取。
- `SceneView.InputEnabled` / `BottomActionButtonsVisible` / `NarrativeEndingEnabled`：读取上面的三个状态。
- `NightSceneBootstrap`：仅用于 `Night1.unity` 单夜回归；M2 的 `Run.unity` 使用上面的组合。

M2 HUD 请用独立 Canvas，`sortingOrder = 10`，并保持自己的 `GraphicRaycaster` 和全屏遮罩。
M1 的 Canvas 不会拦截 M2 Canvas 的输入。

---

## 3. SceneEvent 与 M2 埋点映射

M1 不发送 `run_started / day_started / post_solve_investigation / survey_answered /
cycle_summary_viewed / ending_triggered`，这些由 M2 根据 Run 流程补齐。
`room_id / kind / selected_item` 不在 `SceneEvent` 字段中，M2 可按 `hotspot_id` 查当前 `SceneScript`。

| M1 事件 | 字段口径 | M2 对应埋点 |
| --- | --- | --- |
| `hotspot_clicked` | `hotspot_id`；`item_id` = 点击时选中的道具（可为空） | `hotspot_clicked`（`room_id / kind` 查脚本，`selected_item = item_id`） |
| `item_picked` | `item_id`；`hotspot_id` = 来源热点（机关奖励时为机关热点） | `item_picked` |
| `item_used` | `hotspot_id`；`item_id` = 选中道具；`correct` = 命中的规则是否真正接受该道具 | `item_used`（`accepted = correct`） |
| `mechanism_attempt` | `mechanism_id`；`correct`；`value` = 该机关第几次尝试（从 1 起）；`seconds` = 打开面板后耗时 | `mechanism_attempt`（`type` 查脚本） |
| `mechanism_solved` | `mechanism_id`；`correct = true`；`value` = 尝试序号；`seconds` | `mechanism_solved` |
| `hint_opened` | `value` = 提示等级（1–3） | `hint_opened` |
| `day_completed` | `seconds` = 本次加载到完成的总耗时 | `day_completed` |

事件顺序：

- `hotspot_clicked` 最先；
- 道具命中规则时，`item_used` 先于 `item_picked` 和状态副作用；
- 机关先发 `mechanism_attempt`，成功后再发 `mechanism_solved` 和奖励 `item_picked`；
- 最后一个目标达成时，`day_completed` 在该次交互末尾只发一次。

### 3.1 M2 的 metrics 汇总公式

- `duration_seconds`：M2 从脚本加载完成到 `Completed` 的墙钟时间，保留 1 位小数；
- `puzzle_total = max(1, script.mechanisms.Length)`；
- `puzzle_solved` = 不同 `mechanism_solved.mechanism_id` 的数量；
- `hint_levels_used` = 所有 `hint_opened.value` 的最大值，没有则为 0；
- `wrong_attempts` = `mechanism_attempt` 且 `correct == false` 的次数；
- `item_interactions` = `item_used` 事件总数（包括被规则拒绝的使用）；
- `investigations_total` = `script.rooms[].hotspots[]` 中 `kind == "inspect"` 的热点数；
- `investigations_done` = `hotspot_clicked` 中出现过的、且对应脚本热点 `kind == "inspect"` 的
  distinct `hotspot_id` 数；
- `abandoned`：M2 自己的放弃标志；放弃时按契约发送 `abandoned=true` 且其余指标为 0。

`post_solve_investigation` 可由 M2 在收到 `mechanism_solved` 后，对下一次 `hotspot_clicked` 生成；
`after_mechanism_id` 和 `seconds_on_hotspot` 由 M2 自己记录。M1 不负责该事件。

### 3.2 特殊行为

- `use_target` 的 `accepts` 为空的规则在选中任意道具时仍会匹配，此时 `item_used.correct = false`。
  M2 若按 `item_used` 计数，仍按契约计为一次道具交互。
- `hotspot_clicked` 即使点击的是机关面板入口也会先发送一次；机关面板确认只走
  `mechanism_attempt` / `mechanism_solved`。
- 当前第一夜脚本里的 `lamp_glow` 是装饰性 inspect 热点（`label` 为空），`toolbox_open` 是
  工具箱打开后的状态热点。M2 的 `investigations_total/done` 应按脚本自动统计，不要写死。

---

## 4. 状态、恢复与提示

- `SceneState` 只包含共享契约的四个字段：`flags / inventory / selected_item / solved_mechanisms`。
- `Restore` **不会**重发 `day_completed`，也不会发送其他事件；恢复已完成状态时 `Completed = true`。
- 提示进度、每机关尝试次数、当前机关面板状态、点击计时都**不在** SceneState 中。
  M2 已经通过事件流自行累计；跨日不恢复这些临时计数。
- `Snapshot` 会保留已完成状态；如果 M2 需要显示“当日已结算”，应以服务端/Mock 的
  `already_completed` 和自身流程为准。
- `SceneRuntime` 只在主线程使用；不要在后台线程调用 `Load/Interact/SubmitMechanism`。
- M1 按 P1 契约从脚本读取 `mechanisms[].answer` 并在本地判定；M2 不要把 `answer` 上报给 M3。

---

## 5. 冻结边界与待办

**M1 冻结范围**：`SceneScriptModels / SceneScriptLoader / SceneRuntime / SceneView /
SceneScriptValidator` 的公开行为。M2 不应修改其私有字段，也不应复制规则求值逻辑。

**M2 待实现（不在本次交接内）**：

1. `RunModels / IRunApi / HttpRunApi / MockRunApi` 与 `RunController` 状态机；
2. `RunHud / RunMenuView / DaySummaryView / CycleSummaryView / EndingView`，Canvas
   `sortingOrder = 10`；
3. 用 §3 的映射实现 `RunTelemetry` 与 metrics 汇总；
4. `Resources/run_mock/*.json` 与完整 15 天 Mock 周目；
5. `Assets/Scenes/Run.unity` 与 `RunSceneBootstrap`；
6. 本地缓存、恢复、断网补交和 M3 真实接口切换；
7. `Night1.unity` 单夜回归保持通过。

**已知取舍**：

- M1 自己携带一套底部提示/重开 UI；M2 接管后调用 `SetBottomActionButtonsVisible(false)` 隐藏。
- M1 默认在 `Completed` 时自动显示 `narrative.memory/outro` 弹层；M2 显示自己的 DaySummary 前
  调 `SetNarrativeEndingEnabled(false)` 关闭该自动弹层。
- M1 不提供 `SceneRuntime.SetInputEnabled`；输入锁在 `SceneView` 上，M2 的独立 Canvas 不受影响。
- 本地重开按钮只重置 `SceneRuntime`，不会通知 `RunController`；M2 接管时必须隐藏它。

---

## 6. M1 验收证据

验收环境：Unity **2022.3.6f1c1**，batchmode；`Night1.unity` 中入口为 `NightSceneBootstrap`
（`scriptResourcePath = night_scripts/night1`），`Night1Controller` 已移除。

| 项目 | 结果 |
| --- | --- |
| Unity 编译 | 0 error |
| `ValidateNightScriptsBatch` | 2 个脚本，0 error / 0 warning |
| `NightRuntimeSelfTests.RunAll` | 100 项断言通过 |
| `NightViewSmokeTests.RunAll` | 32 项断言通过（含 parts 造型、换脚本重建、M2 输入锁/按钮隐藏/自动结局抑制） |
| `NightPlayModeSmokeTests.RunBatch` | 28 项断言通过（真实 Play Mode 第一夜全流程） |

日志：`unity/Logs/m1-handoff-compile.log`、`m1-handoff-validate.log`、`m1-handoff-selftests.log`、
`m1-handoff-viewsmoke.log`、`m1-handoff-playmode.log`。

当前环境没有可用的 `git` CLI，因此本次未生成 commit；集成方提交时建议使用
`feat(M1): ...` 并在提交说明中引用 M1 与本文档。
