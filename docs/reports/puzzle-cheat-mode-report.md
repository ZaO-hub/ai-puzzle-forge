# 谜题重建 · 第七轮：作弊模式（快速跳过本夜）

| 项 | 值 |
| --- | --- |
| 日期 | 2026-12-23 |
| 上一轮 | [第六轮：真实 API、按天生成与线索闭环](puzzle-api-on-demand-report.md) |
| 目标 | 在 Unity 中提供一个开发用开关，快速跳过当前夜晚，直接进入下一夜且不扣灯油 |
| 范围 | `RunSceneBootstrap`、`RunController`、`RunHud`、`Run.unity` 的作弊显示 |

## 1. 开关

`Run.unity` 的 `RunScene` 对象上新增：

```text
Cheat
  Cheat Mode  [ ]    // 默认关闭
```

勾选后：

- Day 顶栏出现红色 `跳过本夜` 按钮；
- 按钮只在夜间界面且非结算/确认弹层时可点；
- 关闭时 HUD 不生成该按钮。

## 2. 跳过逻辑

点击 `跳过本夜` 后：

1. 用当前脚本构造一份“满指标”`DayMetrics`：
   - 机关数量作为 `puzzle_total`，并全部算作已解；
   - 时长等于 `estimated_seconds`，速度分满；
   - 提示、错误尝试为 0；
   - 调查计数为 0/0（评分公式给满分）；
   - `abandoned = false`。
2. 调用与正常完成完全相同的 `CompleteDay` 链路；
3. 得分应为 100，灯油不减少；
4. 如果这次完成没有触发结局，自动越过日结和周期总结，直接加载下一夜；
5. 如果触发了结局（例如周期失败或灯油耗尽），停在正常的结算/结局流程，不跳过结局。

所以它不是伪造本地状态，而是仍然经过 Mock / 真实 API 的结算；同一套作弊逻辑在 Mock 和真实 API 下都能工作。

## 3. 验证

隔离副本中新增临时 Play Mode 探针，自动点击：

- 开始守夜 → 第 1 夜；
- 点击 `跳过本夜`；
- 等待进入第 2 夜；
- 检查灯油数。

结果：

```text
[RunCheatProbe] PASS day 1 -> 2, lives=3
```

同时回归：

- `RunPlayModeSmokeTests`：PASS，72 assertions；
- `RunSelfTests`：PASS，295 assertions（作弊模式不改变 Mock 的评分与结局逻辑）。

## 4. 使用方式

1. 打开 `Assets/Scenes/Run.unity`。
2. 选中 `RunScene`，在 Inspector 的 `Cheat` 分组勾选 `Cheat Mode`。
3. Play → 开始守夜，顶栏会出现 `跳过本夜`。
4. 如果是真实 API 模式，下一夜仍会由后端按需生成；如果是 Mock，则从本地 deck 继续。

注意：`Cheat Mode` 默认关闭；只应在开发/验收时勾选。
