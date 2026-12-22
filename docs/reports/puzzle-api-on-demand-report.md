# 谜题重建 · 第六轮：真实 API、按天生成与线索闭环

> **后续补充：** 新增了开发用 `Cheat Mode` 开关和 `跳过本夜` 按钮，见 [第七轮报告](puzzle-cheat-mode-report.md)。

| 项 | 值 |
| --- | --- |
| 日期 | 2026-12-22 |
| 上一轮 | [第五轮：肉鸽每日不重复与谜题池扩展](puzzle-roguelike-report.md) |
| 目标 | Unity 不再只依赖预先铺好的 Mock deck；后端每个新天实时生成新场景脚本，线索必须关联机关且实际可收集 |
| 范围 | `RunService` 按需生成、`NightgenService.generate_for_run`、`Run.unity` API 模式、线索卡 `mechanism_id` 与校验 |

## 1. 真实 API 按天生成

### 1.1 后端

新增设置：

```text
PUZZLEFORGE_GENERATE_DAILY_SCRIPTS=true
```

- 默认开启；测试 fixture 显式关闭以保留旧的预生成选择测试。
- `GET /v1/runs/{run_id}/days/{day}` 没有待用脚本时，`RunService` 会调用
  `NightgenService.generate_for_run` 生成一条新脚本；生成失败才回退到已存脚本。
- `generate_for_run` 的行为：
  1. 只选覆盖当前 tier/cycle 的模板；
  2. 用最近 3 天的模板和机制签名做**加权**避重，最近一天权重最高；
  3. 用 `run_id:day:tier:cycle` 派生 variant，避免同模板/同 tier 生成相同 fills；
  4. 有 LLM 时先走 LLM，失败或重复时才用离线模板；
  5. 生成后写 `night_scripts` 并返回 `DayPayload`；
  6. 同一 `pending` 日重复请求仍返回同一脚本。
- 脚本池里已有的 `used_script_ids` 仍会阻止同一局重复。

### 1.2 Unity

- `Run.unity` 的 `RunSceneBootstrap.useMock` 已改为 `false`，默认走真实
  `HttpRunApi`；需要离线联调时可在 Inspector 勾选 `Use Mock`。
- `ApiConfig.asset` 的超时改为 60 秒，给按需 LLM 生成留出时间。
- `RunPlayModeSmokeTests` 在进入 Play 前把场景 bootstrap 强制设回 Mock，保证自动化测试不依赖服务器。

## 2. 线索不再允许“找不到来源”或“没用上”

### 2.1 数据关联

线索卡现在是：

```json
{"id": "clue_breaker_legend", "title": "拉闸图例", "text": "...", "source": "工作台接线图", "mechanism_id": "breaker"}
```

- 模板 `clue_slots.from_mechanism` 会自动写入 `mechanism_id`；
- 手工脚本（`example_multirooms`）也补上了 `mechanism_id`；
- 手记显示 `用于机关：…`，让玩家知道线索服务于哪个机关。

### 2.2 校验规则

Python 与 C# 校验器都新增：

- 每张线索卡必须有 `mechanism_id`，且机关必须存在；
- 线索卡必须至少被一个 `add_clue` 效果交付；
- 同一机关不允许同时有“手记线索卡”和“机关面板内联 clue”两套重复线索；
- 模板校验要求每个 `clue_slots` 至少被一个热点引用；
- `example_multirooms` 的第三条提示不再直接给答案，只指向手记里的两条线索。

因此以下情况现在直接是校验错误，而不是“看起来有线索但用不上”：

- 线索卡无人交付；
- 线索卡没有关联机关；
- 线索卡与机关面板线索重复。

## 3. 验证结果

### 3.1 后端

```text
cd server
python -m pytest
115 passed
```

新增测试：

- 5 天按需生成：脚本全部不同，模板不连续重复；
- 生成池全部 57 条脚本：每张线索卡都有 `mechanism_id`，且全部被 `add_clue` 交付；
- 删除 `add_clue`、缺少 `mechanism_id`、机关面板重复线索三种场景都被拒绝。

### 3.2 真实 HTTP 联调

在 8078 验证服务器上（离线 LLM）跑 8 天：

- 8 个脚本全部不同；
- 出现 lighthouse/tool/tide/stair 4 种模板；
- 没有连续两天使用同一模板；
- 所有生成的线索卡都能找到对应的 `mechanism_id`。

在 8077 服务器上（`llm_mode=deepseek-flash`）跑 4 天：

- 4 个脚本不同；
- 模板为 lighthouse → tool → tide → lighthouse；
- Day 1 / Day 4 实际为 `source=llm`；Day 2 的 tool_room 使用模板回退；
- 线索卡都与机关关联。

Unity 实机探针也跑通了：`Run.unity` 在 `Use Mock = false` 下进入 Play，点击
“开始守夜”后成功拿到后端按需生成的 Day 1 脚本
`ns_tool_room_v1_t1_c1_3d9458bb`（`tool_room_v1`，2 张线索卡，均带 `mechanism_id`）。


### 3.3 Unity（隔离副本）

| 验证 | 结果 |
| --- | --- |
| `NightScriptValidationMenu.ValidateNightScriptsBatch` | 82 个夜间脚本，0 errors / 0 warnings |
| `NightRuntimeSelfTests.RunAll` | PASS，128 assertions |
| `NightViewSmokeTests.RunAll` | PASS，44 assertions（线索卡显示“用于机关”） |
| `NightPlayModeSmokeTests.RunBatch` | PASS，28 assertions |
| `RunSelfTests.RunAll` | PASS，295 assertions |
| `RunPlayModeSmokeTests.RunBatch` | PASS，72 assertions（进入 Play 前强制 Mock） |

## 4. 运行方式

1. 启动后端：

   ```bash
   cd server
   python -m uvicorn app.main:app --port 8077
   ```

2. 在 Unity 打开 `Assets/Scenes/Run.unity`，确认 `RunScene` 的 `Use Mock` 未勾选。
3. 点 Play，选择“开始守夜”；每次新的一天会向后端请求并按需生成新脚本。
4. 需要查看生成结果时，Console 会打印 `generated night ... for run ... day ...`。

## 5. 当前边界

- 生成仍基于 6 个房间模板和 4 种机关；本轮没有新增第 5 种机关；
- 8077 的开发存储是内存模式，重启会丢失已生成脚本和进行中的周目；要持久化需切换 Mongo；
- 评分改革仍按用户要求跳过；
- 按需生成会增加 API 延迟与 LLM 成本；失败时会退回离线模板，保证有题可玩。
