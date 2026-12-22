# M2 · Mock 15 天周目验证报告

> **后续更新：** Mock 已不再按两个脚本交替。现在第 1 天用 Night1，之后从 57 条生成脚本 + 多房间示例组成的 deck 中按 tier/cycle/模板/机制去重选择；`Run.unity` 现已默认真实 API，Mock 可通过 `Use Mock` 切回。见 [肉鸽与谜题线报告](../../reports/puzzle-roguelike-report.md) 和 [真实 API 按天生成报告](../../reports/puzzle-api-on-demand-report.md)。本文 §2 的旧配置描述保留为历史记录。

| 项 | 值 |
| --- | --- |
| 日期 | 2026-12-21 |
| 对应工作包 | M2 · 周目循环与结算 UI |
| 分支 | `feature/wp-m2-run-loop` |
| Unity | 2022.3.6f1c1（batchmode） |
| Mock 配置 | `Assets/Resources/run_mock/mock_config.json`，`mode = auto` |
| 相关接口 | [`M2-run-loop-client.md`](M2-run-loop-client.md)、[`M1-to-M2-handoff.md`](M1-to-M2-handoff.md)、[`00-shared-contracts.md`](00-shared-contracts.md) |

## 1. 结论

**Mock 数据层已跑通完整 15 天周目循环，并验证了第 16 天起的无周期总结行为。**

具体来说，`RunSelfTests` 的 `TestMockFullLoop` 用 `MockRunApi` 驱动：

- 第 1 天创建周目，连续完成第 1–16 天的日结算；
- 第 5 / 10 / 15 天返回周期总结，`cycle.passed = true`；
- 第 16 天 `cycle = null`，不弹周期总结；
- 第 16 天完成后周目仍为 `active`，进入第 17 天（周期 4）；
- 四个结局另有 `TestMockEndings` 通过 `force_end_1..4` 分别触发并验证；
- 放弃本夜、灯油归零、同日恢复、重复 `/complete` 幂等也已覆盖。

**当前验证边界：**

- 15 天循环的完整自动化验证在 **Mock API 与周目规则层** 完成；
- Play Mode 的 UI 自动化已覆盖：菜单 → 第 1 天真实解谜 → 可选问卷 → DaySummary → 第 2 天 → 放弃确认 → DaySummary → 返回菜单 → 继续；
- **尚未**用 Play Mode 自动点击的方式逐日走完第 1–15 天的全部 UI 弹层（第 1–2 天已覆盖），该部分需要在 Unity 编辑器关闭后补跑；
- 真实 M3 后端尚未接入，`HttpRunApi` 只完成了编译与代码路径，未对真实 `/v1/runs` 服务做过联调；
- 关卡内容仍由 M1 的两个样例脚本轮流提供（见 §6），正式内容属于 M5 / M4。

## 2. 验证环境与入口

- 场景：`Assets/Scenes/Run.unity`
- 入口：`RunSceneBootstrap`（`useMock = true`）
- Mock 配置资源：`Resources/run_mock/mock_config.json`

```json
{
  "mode": "auto",
  "script_resources": [
    "night_scripts/night1",
    "night_scripts/example_multirooms"
  ]
}
```

`MockRunApi` 内部按 `(day - 1) % script_resources.Length` 取脚本；当前因此表现为两个脚本交替出现。

## 3. 15 天流程验证矩阵

`TestMockFullLoop` 使用 `pass_all` 模式 + 每项指标拉满的合成 metrics，因此每天得分均为 100。验证点如下：

| 天数 | 周期 | 验证内容 |
| ---: | ---: | --- |
| 1–4 | 1 | 正常日结算；`cycle = null`；`ending = null`；进入下一天 |
| 5 | 1 | 返回 `cycle`；5 个日分、5 项 `tier_curve`、`passed = true`；无 ending |
| 6–9 | 2 | 正常日结算；无周期总结 |
| 10 | 2 | 返回第 2 周期总结；通过；进入第 3 周期 |
| 11–14 | 3 | 正常日结算；无周期总结 |
| 15 | 3 | 返回第 3 周期总结；通过；进入第 16 天 |
| 16 | 4 | **无周期总结**；`cycle = null`；无 ending；继续进入第 17 天 |

循环结束后断言：

- `RunState.status = active`，`day = 17`，`cycle = 4`；
- `/complete` 对同一 `(run_id, day)` 重复调用返回同一结果，且存储重放时 `null` 的 `cycle / ending / next` 保持为 `null`；
- 日结算幂等、灯油保持 3 格。

## 4. 四个结局验证

由 `TestMockEndings` 覆盖（合成满分 metrics + 对应强制模式）：

| Mock 模式 | 结局 | 触发日 | 已通过周期数 |
| --- | --- | ---: | ---: |
| `force_end_1` | `end_1`《灯灭》 | 5 | 0 |
| `force_end_2` | `end_2`《回声》 | 10 | 1 |
| `force_end_3` | `end_3`《雾潮》 | 15 | 2 |
| `force_end_4` | `end_4`《长明》 | 18 | 3 |

断言内容：`ending_id / cycles_passed / day` 正确，`title` 与 `text` 非空，此时 `next = null`，随后 `GetRun` 返回 `status = ended` 且 `ending_id` 一致。

另外 `TestMockAbandonLives` 验证：

- 连续放弃第 1/2/3 夜：灯油 3 → 2 → 1 → 0；
- 每次 `score = 0`、`lives_delta = -1`；
- 第 3 夜灯油归零触发 `end_1`，`next = null`，周目结束。

## 5. Play Mode UI 覆盖

`RunPlayModeSmokeTests`（72 条断言）覆盖：

1. 启动进入菜单，显示“开始守夜 / 继续守夜”；
2. 点击“开始守夜”进入第 1 天，加载 `night1` 脚本；
3. HUD 显示，M1 的底部提示/重开按钮隐藏、自动结局弹层关闭；
4. 通过真实 `SceneRuntime` 流程解开第一夜，触发“本夜完成”弹层并锁定 M1 输入；
5. 点击问卷按钮后上报 `survey_answered`；
6. 点击“完成本夜”进入 DaySummary，展示分数/分项/灯油/问卷回显；
7. 验证 `run_started / day_started / hotspot_clicked / item_picked / item_used / mechanism_attempt / mechanism_solved / hint_opened / post_solve_investigation / survey_answered / day_completed` 均有上报；
8. 点击“进入下一夜”进入第 2 天，`day_started` 再次上报；
9. 打开“放弃本夜”确认框并可取消；确认后进入 DaySummary，分数 0、灯油 −1；
10. DaySummary 返回菜单，再点“继续守夜”恢复当前周目；
11. 完成场景时 telemetry 计数已写入缓存（验证同一天恢复不会提交空 metrics）。

## 6. 已知限制与后续工作

| 限制 | 说明 / 后续 |
| --- | --- |
| 关卡内容重复 | 当前 Mock 只用 M1 的两个样例脚本（`night1` / `example_multirooms`）轮流；正式关卡由 **M5 模板 + M4 生成** 产出，再由 **M3** 按 `(day, tier)` 下发 |
| 完整 15 天 UI 自动点击未跑 | 目前 15 天循环由 `TestMockFullLoop` 在 MockRunApi/规则层完成；Play Mode 自动化覆盖第 1–2 天及放弃/恢复。补跑时需要关闭占用项目的 Unity 编辑器实例 |
| M3 未联调 | `HttpRunApi` 已实现并编译通过，但当前仓库还没有可用的 Run API 服务端接口；切换到真实后端需要 M3 完成并填入 `ApiConfig` |
| 全部指标拉满的合成 metrics | `TestMockFullLoop` 中的完美 metrics 用于验证流程，不代表真实场景可操作性；真实第一夜交互与计分由 Play Mode 冒烟覆盖 |
| 评分权重 | 最终采用原始权重：完成度 35% / 速度 25% / 提示 15% / 失误 15% / 调查 10%（权重调整实验已在 `7ca37f1` 回退） |

## 7. 测试命令与证据

在 `unity/` 目录执行：

```powershell
$unity = 'C:\Program Files\Unity\Hub\Editor\2022.3.6f1c1\Editor\Unity.exe'

# mock 15 天循环、4 结局、评分、埋点、缓存恢复
& $unity -batchmode -nographics -quit -projectPath . `
  -executeMethod PuzzleForge.Editor.RunSelfTests.RunAll `
  -logFile Logs\m2-weights-revert-selftests.log

# Play Mode：菜单 -> 第 1 天真实场景 -> 问卷 -> 结算 -> 第 2 天 -> 放弃 -> 恢复
& $unity -batchmode -nographics -projectPath . `
  -executeMethod PuzzleForge.Editor.RunPlayModeSmokeTests.RunBatch `
  -logFile Logs\m2-fix-playmode.log
```

最近的验收日志：

| 日志 | 结果 |
| --- | --- |
| `unity/Logs/m2-weights-revert-selftests.log` | `[RunSelfTests] PASS: 269 assertion(s)` |
| `unity/Logs/m2-fix-playmode.log` | `[RunPlaySmoke] PASS: 72 assertion(s)` |
| `unity/Logs/m2-reg-validate.log` | 2 个脚本，0 error / 0 warning |
| `unity/Logs/m2-reg-selftests.log` | `[NightSelfTests] PASS: 100 assertion(s)` |
| `unity/Logs/m2-reg-viewsmoke.log` | `[NightViewSmoke] PASS: 32 assertion(s)` |
| `unity/Logs/m2-reg-nightplay.log` | `[NightPlaySmoke] PASS: 28 assertion(s)` |

## 8. 手动试玩方式

1. 用 Unity 2022.3 打开 `unity/`；
2. 打开 `Assets/Scenes/Run.unity`，直接 Play；
3. 默认是 Mock 模式，点“开始守夜”；
4. 想看 4 个结局，可临时把 `RunScene` 上的 `Mock Outcome` 设为：
   - `force_end_1` → 第 5 天 End1
   - `force_end_2` → 第 10 天 End2
   - `force_end_3` → 第 15 天 End3
   - `force_end_4` → 第 18 天 End4
   - `pass_all` → 一直通过，用于验证 15 → 16 天无周期总结
   - 留空或 `auto` → 按 metrics 正常计分

## 9. 提交记录

```text
7ddf6f9 feat(M1): data-driven SceneScript runtime (scene engine v1)
6ddbd6a feat(M2): run loop, day/cycle settlement, endings, survey, telemetry and cache
88eeb76 fix(M2): preserve daily telemetry counters when resuming a day
e68bc4d feat(M2): rebalance DayScore weights (completion 45%, mistake 5%)
7ca37f1 Revert "feat(M2): rebalance DayScore weights (completion 45%, mistake 5%)"
```
