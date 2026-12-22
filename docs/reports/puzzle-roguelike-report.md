# 谜题重建 · 第五轮：肉鸽每日不重复与谜题池扩展

> **第六轮已更新：** Unity 已切到真实 API，后端按天生成新脚本；线索卡增加 `mechanism_id`，未交付、无机关关联或与面板重复的线索会被校验器拒绝。见 [第六轮报告](puzzle-api-on-demand-report.md)。

| 项 | 值 |
| --- | --- |
| 日期 | 2026-12-22 |
| 上一轮 | [第四轮：守夜手记与并行线索链](puzzle-notebook-report.md) |
| 目标 | 让同一周目的每一天不再重复同一谜题，并把多种模板/机制铺进 Unity Mock 与真实生成 |
| 范围 | `RunService` 选脚本、`MockRunApi` deck 选择、`Resources/night_mock/`、`tool_room_v1` 双线索链 |
| 明确跳过 | 评分改革（按用户要求不做） |

## 1. 真实后端：同一周目不重复脚本

`RunService` 的脚本选择改为：

- `used_script_ids` 保存**整局**已用脚本，不再只保留最近 10 个；
- 先按 tier 距离寻找“尚未使用”的脚本，再考虑 cycle；
- 同 tier/cycle 内，用最近 3 天的 `template_id` 和机制组合签名排序，优先换模板、换机关组合；
- 只有脚本池耗尽才回退复用；
- 同一天重复 `GET /days/{day}` 仍复用 pending 脚本。

验证：

- 生成池 57 条脚本；
- 15 天周目测试：15 个 `script_id` 全部不同，且至少出现 3 种模板；
- 相关测试在 `test_generated_pool_never_repeats_a_script_across_run_days`。

## 2. Unity Mock：从两条脚本交替改为 58 条 deck

以前 Mock 只在 `night1` 和 `example_multirooms` 之间交替。现在：

- 第 1 天固定使用 `night_scripts/night1` 的 tier 1 教学变体；
- 第 2 天起从 58 条候选（57 条离线生成脚本 + `example_multirooms`）中选择；
- 选择按当前 tier、cycle、最近模板、最近机制组合排序；
- 同一天 `GetDay` / `CompleteDay` 复用 pending 资源；
- 已用 script_id 写入 `MockRunRecord`，池耗尽才回退；
- Mock 结果仍写入 `PlayerPrefs`，重启可继续。

`Resources/night_mock/` 的 57 条脚本覆盖：

| 模板 | 机制 | 作用 |
| --- | --- | --- |
| `lighthouse_hall_v1` | `mirror_light` | 光路空间推理 |
| `tool_room_v1` | `switch_sequence` | 拉闸顺序 + 双线索卡 |
| `tide_room_v1` | `slider` | 潮汐刻度 |
| `stairwell_v1` | `switch_sequence` | 楼梯间顺序 |
| `power_room_v1` | `switch_sequence` + `symbol_lock` | 多机关组合 |
| `signal_room_v1` | `slider` + `switch_sequence` + `symbol_lock` | 高 tier 双线索链 |

Unity 侧 `RunSelfTests` 的 16 天 Mock 周目现在断言：

- 16 天没有重复 `script_id`；
- 至少出现 3 种模板。

## 3. 谜题线扩展

- `tool_room_v1` 新增两条手记线索：工作台“拉闸图例”和墙角“刻痕顺序”，`breaker` 不再直接显示派生线索。
- `signal_room_v1` 已有值班守则/日志残页两条线索，现与工具间形成低 tier 与高 tier 的两处“编织型”样本。
- Unity Mock deck 让 mirror / symbol / switch / slider 四类机制和 6 个模板在同局中轮换，不再只靠 Night1 与 example。
- 线索卡会通过手记按钮显示，并在同一天快照中保留。

## 4. 验证结果

### 4.1 后端

```text
cd server
python -m pytest
112 passed
```

离线生成仍为 `requested 57 / ok 57 / errors 0`。报告见
[nightgen-report.md](nightgen-report.md)，其中 `clues` 列已显示工具间与信号室的 clue id。

### 4.2 Unity（隔离副本）

| 验证 | 结果 |
| --- | --- |
| `NightScriptValidationMenu.ValidateNightScriptsBatch` | 82 个夜间脚本，0 errors / 0 warnings |
| `NightRuntimeSelfTests.RunAll` | PASS，127 assertions |
| `NightViewSmokeTests.RunAll` | PASS，44 assertions |
| `NightPlayModeSmokeTests.RunBatch` | PASS，28 assertions |
| `RunSelfTests.RunAll` | PASS，295 assertions（含 16 天不重复与模板多样性） |
| `RunPlayModeSmokeTests.RunBatch` | PASS，72 assertions |

## 5. 还没做的

1. 没有新增第五种机关类型；本轮扩展的是模板、机制组合、双线索链和每日 deck；
2. 评分改革已按用户要求跳过；
3. 手记仍只在本夜保存；
4. 音效、震屏没有补；
5. 57 条 deck 能覆盖 15 天周目，但更长周目最终仍会耗尽并回退；无限不重复需要在线生成或更多内容。

## 6. 下一步

- 如果继续做“解谜不单一”，下一步应新增一种非锁类机关（演绎板/约束网格）；
- 如果要扩展肉鸽寿命，可把 deck 从 57 条扩到按模板生成更多变体，或接真实后端按局生成；
- 声音/震屏和跨夜手记仍是较小的体验补完项。
