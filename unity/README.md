# Unity 客户端（PuzzleForge）

本目录是可直接用 Unity 2022.3 LTS 打开的项目。当前包含三条线：

- **M1 场景引擎**：`SceneScript v1` 数据驱动的夜间场景，本地单机，可离线运行；
- **M2 周目循环**：菜单 → 夜晚 → 日/周期结算 → 4 结局、灯油、问卷、埋点与本地缓存（默认走真实 M3 API，可切 Mock）；
- **P0 后端联机线**：后端作答、计时、埋点与离线兜底（`Core/`、`Runtime/`、`UI/`），需要 API Key。

M1 的字段契约以 [`docs/work-packages/00-shared-contracts.md`](../docs/work-packages/00-shared-contracts.md) §6/§8 为准。

## M1：数据驱动的夜间场景（推荐先玩这个）

- 打开 **`Assets/Scenes/Night1.unity`**，直接点 Play。
- 入口是 `NightSceneBootstrap`，默认从 `night_catalogs/night1` 的变体目录中随机加载一套第一夜脚本，
  再创建 `SceneRuntime` + `SceneView`。**不再有 `Night1Controller`**，第一夜流程完全由 JSON 驱动。
- 场景在运行时由代码生成：房间剪影、热点、物品栏、消息栏、三级提示、开场/结局弹层、
  四种机关面板（光路镜阵 / 符号锁 / 开关序列 / 滑块）。
- 不需要后端、API Key 或美术资源；答案按 P1 约定放在本地脚本里。
- 想重建场景：菜单 `PuzzleForge > Setup Night 1 Scene`。
- 操作：点场景物件观察/拾取；点物品栏选中道具，再点场景物件使用；再点一次已选中的道具查看说明。
- 重开时镜阵会变：`Resources/night_catalogs/night1.json` 的 `variants` 列出 `night1` 与
  `night1_v2`–`night1_v4` 四套 tier 1 同剧情、不同光路布局的脚本，`NightSceneBootstrap`
  每次进入场景随机选一套；同一 catalog 的 `entries` 还有 tier 2–6 变体供 Mock Run 使用。
- 镜阵表现：光束是真实的线段光路（不是只亮格子）、镜片用旋转斜线表示并做 90° 过渡、
  照到目标时目标有脉冲光晕，错误确认时光束短暂闪红。
- 手记：底栏的 `手记` 按钮打开本夜线索卡。`example_multirooms` 的潮汐室刻痕与配电室
  旧纸条分别收集两条线索，按钮显示 `手记 2/2`；每张卡会显示 `用于机关：…`。线索卡随
  `SceneState` 快照保存，切脚本时重置；没有关联机关或无法收集的线索会被校验器拒绝。
- 攻略（测试用）：撬棍 → 撬工具箱 → 螺丝刀 → 拆潮汐图 → 灯芯 → 转动光路镜匣的镜片拿煤油 →
  灯：装灯芯、倒煤油、点火 → 提灯 → 放上信号台。

第一夜的 6 个关键阶段（拾撬棍、开工具箱、拆图、解镜阵、点灯、放灯）在脚本中对应
8 次最小交互动作，`meta.step_count` 记录的是后者。

## M2：无尽守夜周目循环（真实 API 默认，Mock 可离线）

- 打开 **`Assets/Scenes/Run.unity`**，直接点 Play。入口是 `RunSceneBootstrap`，
  默认 `Use Mock = false`，走真实 `/v1/runs` API；请先启动后端
  （`cd server && python -m uvicorn app.main:app --port 8077`，`ApiConfig.asset` 已指向该地址和开发 Key）。
- 后端每个新天会按当前 `run_id / day / tier / cycle` **实时生成**一条新场景脚本，
  并优先换模板、换机关组合；同一局内已用 `script_id` 不重复，线索卡必须关联到机关并实际可收集。
- 没有后端时可临时勾选 `RunScene` 的 `Use Mock`：走 `Resources/run_mock/mock_config.json`
  与本地 `MockRunApi`，不需要 API Key。
- 流程：`Menu`（开始守夜 / 继续守夜）→ `Day`（M1 SceneView + sortingOrder=10 的
  M2 顶栏）→ 本夜完成弹层（可选问卷：简单 / 适中 / 困难 / 跳过）→ `DaySummary`
  → 第 5/10/15 天 `CycleSummary` → 第 16 天起无周期总结 → `Ending`（4 结局）。
- 顶栏按钮：`提示`（调用 `SceneRuntime.RequestHint` 并显示在 HUD）、`放弃本夜`
  （确认后按契约提交 `abandoned=true`、其余指标为 0，灯油 -1）、`退出`（进行中的
  夜晚需先放弃并在结算页返回菜单）。
- M1 的底部提示/重开按钮会被隐藏（`SetBottomActionButtonsVisible(false)`），M1 自动
  记忆/结局弹层被关闭（`SetNarrativeEndingEnabled(false)`），M2 弹层打开时锁定 M1
  输入（`SetInputEnabled(false)`）。
- Mock 模式第 1 天固定走 `night_scripts/night1` 的 tier 1 教学变体；第 2 天起从
  `Resources/night_mock/` 的 57 条生成脚本 + `example_multirooms` 组成的 deck 中选，
  按当前 `tier`/`cycle`、最近模板和机制组合去重；同一周目内不会重复脚本，同一天内
  `GetDay` 与 `CompleteDay` 选到同一脚本。分数、灯油、周期、难度档与结局仍在
  `MockRunApi` 内模拟，状态存 `PlayerPrefs`（重启可继续）。
- 第 1 天的 `night1` 变体仍通过 `night_catalogs/night1` 选择；新周目会换阵并避开
  上一次同 tier 的选择。`MockRunApi` 会把已经用过的脚本记入本局记录，池耗尽才回退。
- **快速触发 4 个结局**：选中场景里的 `RunScene`，在 Inspector 的 `Mock Outcome` 填
  `force_end_1` / `force_end_2` / `force_end_3` / `force_end_4`（或修改
  `Resources/run_mock/mock_config.json` 的 `mode`）：
  - `force_end_1`：第 5 天周期失败 → End1（0 周期）
  - `force_end_2`：第 10 天周期失败 → End2（1 周期）
  - `force_end_3`：第 15 天周期失败 → End3（2 周期）
  - `force_end_4`：三周期通过后第 16–18 天灯油耗尽 → End4（真结局）
  - `pass_all`：一直通过（用于验证 15 → 16 天无总结与无尽）；`auto` 为按 metrics 正常计分。
- 本地缓存：`PlayerPrefs["puzzleforge.run_id"]` + `Application.persistentDataPath/run_cache.json`
  （当前日 payload、SceneState 快照、当日 metrics 计数、RunState、待补交结算）。同一天恢复时
  场景状态与 metrics 计数一并恢复，不会因为重进已完成快照而提交空 metrics 导致低分；
  断网时用缓存继续当前日，`/complete` 失败会保存待提交请求，下次启动/继续时先幂等重试。
- **作弊模式**：选中 `RunScene`，在 Inspector 的 `Cheat` 分组勾选 `Cheat Mode`。Day 顶栏会出现
  `跳过本夜` 按钮：提交满分 metrics、不扣灯油，并自动进入下一夜（结束结局时停在正常结算）。
- **切回 Mock / 真实接口**：真实接口是 `Run.unity` 的默认；如需离线测试再勾选 `Use Mock`。
  `Api Config` 指向 `Assets/PuzzleForge/ApiConfig.asset`，填入 API Key 即可，代码无需改动
  （`RunSceneBootstrap` 会创建 `PuzzleForgeClient` + `HttpRunApi` + `TelemetryBuffer`）。
- 重建场景：菜单 `PuzzleForge > Setup Run Scene`。
- 自测：
  - 菜单 `PuzzleForge > Run M2 Run-Loop Self Tests`（Mock 15 天、4 结局、评分、埋点、缓存）；
  - 菜单 `PuzzleForge > Run M2 Play Mode Smoke Test`（真实 Play Mode 走菜单 → 第 1 天 →
    问卷 → 结算 → 第 2 天 → 放弃 → 返回菜单 → 继续）；
  - 命令行与 M1 相同，把 `-executeMethod` 换成
    `PuzzleForge.Editor.RunSelfTests.RunAll`（可加 `-quit`）或
    `PuzzleForge.Editor.RunPlayModeSmokeTests.RunBatch`（不要加 `-quit`）。

## 数据驱动：替换 / 新增场景

所有场景脚本放在 `Assets/Resources/night_scripts/*.json`。

- **替换第一夜**：修改 `night1.json` 即可，不用改 C#；要换文件则在场景里选中
  `NightScene` 的 `NightSceneBootstrap`，把 `Script Resource Path` 设为
  `night_scripts/你的文件名`（不带 `.json`）。
- **变体目录**：`Resources/night_catalogs/<脚本名>.json`（如 `night1.json`）列出同主题的
  多个脚本；`NightSceneBootstrap` 启动时随机选一个。显式加载具体 variant 路径时不会套用目录。
  生成端则由模板的 `layout_bank` 按 tier 自动选择镜阵布局；生成批处理默认会按每组布局数
  自动铺满（`lighthouse_hall_v1` 每个 tier 自动生成 4 条），生成报告带 `layout_ids` 分布。
- **模板线索链**：`tool_room_v1` 把拉闸图例/刻痕顺序拆成手记卡；`signal_room_v1` 把符号盘
  图例/顺序拆成手记卡；两者都设置 `show_clue=false`，机关面板不再直接给答案。
- **Mock 脚本池**：`Resources/night_mock/` 存放离线生成器产出的 57 条脚本
  （6 个模板 × tier/cycle），`Run.unity` 第 2 天起从中抽取；`example_multirooms` 也在池内。
  生成池的 `script_id` 唯一，Mock 和真实后端都会避免同一周目内重复。
- **多房间示例**：`example_multirooms.json` 包含 2 个房间、`switch_sequence` 与 `slider`，
  以及两条分别来自潮汐室和配电室的线索卡；把 `Script Resource Path` 临时改成
  `night_scripts/example_multirooms` 可单独试玩。
- **坐标**：`rect = [x, y, w, h]` 是相对 1920×1080 场景区的归一化坐标，原点左上，y 向下。
  `SceneView.ApplyHotspotRect` 负责换算：
  `x_px = (x + w/2 - 0.5) * 1920`，`y_px = (0.5 - (y + h/2)) * 1080`。
- **多部件造型**：`visual.parts[]` 可以把一个热点画成多个程序化部件，`shape` 支持
  `rect` / `circle` / `glyph` / `glow`，`offset`/`size` 为 1920×1080 参考像素，相对热点
  `rect` 中心，数组顺序就是绘制顺序（后者在上）。`parts` 非空时忽略顶层 `shape/color/rotation/glyph`；
  不写 `parts` 的旧脚本仍按单形状渲染。第一夜的灯、工具箱、撬棍、潮汐图、抽屉、信号台已改用
  `parts` 还原旧原型的造型，并保留工具箱打开后的画面状态。
- **热点可见性**：`requires` 全部置位且 `forbids` 全部未置位时才显示/可点。
- **use_target 规则**：按数组顺序匹配第一条 `requires / forbids / accepts` 全部满足的 rules；
  无匹配时，有选中道具显示 `reject_message`，否则显示 `message`。
- **效果 op**：`give_item` / `consume_item` / `consume_selected` / `set_flag` / `clear_flag` / `message`。
- **机关答案**：`answer` 是字符串数组；`slider` 的数值答案也以字符串保存并按数值比较。

## 本地校验与自测

- 菜单 `PuzzleForge > Validate Night Scripts`：扫描 `Resources/night_scripts/`、
  `Resources/night_variants/` 与 `Resources/night_mock/`，逐文件输出错误/警告，包含引用完整性、
  `rect` 范围、答案合法性、BFS 可达性、答案泄漏检查。
- 菜单 `PuzzleForge > Run Night Runtime Self Tests`：跑第一夜全流程、分支规则、
  Snapshot/Restore、多房间 / 开关 / 滑块、错误脚本校验等编辑器自测。
- 菜单 `PuzzleForge > Run Night View Smoke Tests`：不进入 Play Mode 也构建一遍 uGUI
  （房间、热点、弹层、四个机关面板、Resources 加载与换脚本重建），用于快速定位 UI 构建异常。
- 菜单 `PuzzleForge > Run Night Play Mode Smoke Test`：真正进入 Play Mode，打开
  `Night1.unity`，通过真实 `SceneView` 回调走完第一夜全流程（含开场、光路镜阵、结局弹层）。
- 命令行（在 `unity/` 工程根目录执行）：

```powershell
$unity = 'C:\Program Files\Unity\Hub\Editor\2022.3.6f1c1\Editor\Unity.exe'
& $unity -batchmode -nographics -quit -projectPath . `
  -executeMethod PuzzleForge.Editor.NightScriptValidationMenu.ValidateNightScriptsBatch `
  -logFile Logs\validate.log
& $unity -batchmode -nographics -quit -projectPath . `
  -executeMethod PuzzleForge.Editor.NightRuntimeSelfTests.RunAll `
  -logFile Logs\selftests.log
& $unity -batchmode -nographics -quit -projectPath . `
  -executeMethod PuzzleForge.Editor.NightViewSmokeTests.RunAll `
  -logFile Logs\view-smoke.log

# Play Mode 测试不要加 -quit，测试结束会自行退出编辑器
& $unity -batchmode -nographics -projectPath . `
  -executeMethod PuzzleForge.Editor.NightPlayModeSmokeTests.RunBatch `
  -logFile Logs\play-smoke.log
```

## 目录

```
Assets/Scripts/PuzzleForge/
├── Core/                 # P0 后端 DTO / UnityWebRequest 客户端
├── Runtime/              # P0 状态机 / 难度预测 / 离线缓存
├── Telemetry/            # P0 批量埋点
├── UI/                   # P0 HUD
├── Night/                # M1 场景引擎
│   ├── SceneScriptModels.cs      # SceneScript v1 DTO（JsonUtility 友好）
│   ├── SceneScriptLoader.cs      # Resources / JSON / 文件加载
│   ├── SceneRuntime.cs           # 状态 / 规则 / 目标 / 事件 / 快照
│   ├── SceneView.cs              # 运行时 uGUI 渲染与交互
│   ├── SceneBackdrop.cs          # 六种房间程序化剪影
│   ├── SceneUi.cs                # uGUI 生成辅助
│   ├── MechanismPanel.cs         # 机关面板基类 + 工厂
│   ├── SymbolLockPanel.cs
│   ├── SwitchSequencePanel.cs
│   ├── SliderPanel.cs
│   ├── MirrorLightPanel.cs
│   ├── MirrorLightSolver.cs
│   ├── NightVariantCatalog.cs
│   ├── NightSceneBootstrap.cs    # 场景入口
│   ├── SceneScriptValidator.cs   # 本地校验器（运行时也可用）
│   ├── HotspotBehaviour.cs       # 悬停高亮/缩放
│   └── UiSprites.cs              # 程序化圆形/渐变/光晕
├── Run/                  # M2 周目循环
│   ├── RunModels.cs              # RunState / DayPayload / DayMetrics / ... DTO
│   ├── IRunApi.cs                # Run API 抽象
│   ├── HttpRunApi.cs             # M3 真实接口（复用 PuzzleForgeClient）
│   ├── MockRunApi.cs             # 本地 Mock（评分/周期/灯油/难度/结局）
│   ├── RunJson.cs                # 请求/埋点 JSON 拼装
│   ├── RunCache.cs               # run_id + 当日脚本 + 快照 + 待补交
│   ├── RunTelemetry.cs           # SceneEvent → §7 埋点 + metrics 汇总
│   ├── RunController.cs          # 周目状态机
│   ├── RunUi.cs                  # M2 颜色/控件辅助
│   ├── RunHud.cs                 # 顶栏 / 灯油 / 放弃确认
│   ├── RunMenuView.cs
│   ├── DayCompleteView.cs        # 本夜完成 + 可选问卷
│   ├── DaySummaryView.cs
│   ├── CycleSummaryView.cs
│   ├── EndingView.cs
│   └── RunSceneBootstrap.cs      # Run.unity 入口
└── Editor/
    ├── PuzzleForgeSceneSetup.cs          # 菜单建场景（Main / Night1 / Run）
    ├── NightScriptValidationMenu.cs      # 校验菜单
    ├── NightRuntimeSelfTests.cs          # 运行时自测
    ├── NightViewSmokeTests.cs            # uGUI 构建/换脚本冒烟测试
    ├── NightPlayModeSmokeTests.cs        # Play Mode 第一夜全流程回归
    ├── RunSelfTests.cs                   # M2 Mock/评分/埋点/缓存自测
    └── RunPlayModeSmokeTests.cs          # M2 Play Mode 周目流程回归
Assets/Resources/night_scripts/
├── night1.json               # 第一夜数据化
└── example_multirooms.json   # 多房间 + 开关序列 + 滑块示例
Assets/Resources/night_variants/  # Night1 tier 1–6 变体
Assets/Resources/night_mock/      # 57 条离线生成脚本（Mock deck）
Assets/Resources/night_catalogs/  # 变体目录
Assets/Resources/run_mock/
└── mock_config.json          # Mock 模式/脚本资源列表
Assets/Scenes/
├── Main.unity                # P0 联机线
├── Night1.unity              # M1 单夜回归
└── Run.unity                 # M2 周目入口（默认真实 API；可切 Mock）
```

## 给 M2 的接口说明

M1 已验收并交接；完整接口、事件→埋点映射、metrics 口径与接入示例见
[`M1 → M2 交接文档`](../docs/work-packages/M1-to-M2-handoff.md)。M2 不需要改 `SceneView` 内部：

- M2 的 `RunSceneBootstrap` 组合 `new SceneRuntime()` + `SceneView.Initialize(runtime, script)`；
  `NightSceneBootstrap` 只服务 `Night1.unity` 单夜回归，不用于 `Run.unity`；
- `SceneRuntime`：`Load` / `Reset` / `OnEvent` / `Snapshot` / `Restore` / `Completed` /
  `PendingHints` / `RequestHint` / `Interact` / `SubmitMechanism`；
- 换日脚本时直接调用 `Runtime.Load(newScript)`：`SceneView` 会监听 `OnScriptLoaded` 重建 UI，
  监听 `OnStateChanged` 同步外部 `Load/Reset/Restore` 后的状态；
- `SceneView`：`Initialize`、`SetInputEnabled(bool)`、`SetBottomActionButtonsVisible(bool)`、
  `SetNarrativeEndingEnabled(bool)`；M2 接管提示/放弃时隐藏 M1 本地提示/重开，弹层打开时锁住
  M1 Canvas 的输入，使用自己的 DaySummary 时关闭 M1 自动结局弹层；
- `SceneEvent` 字段与 00 §8 一致（`type / hotspot_id / item_id / mechanism_id / correct / value / seconds`）；
- 事件类型：`hotspot_clicked`、`item_picked`、`item_used`、`mechanism_attempt`、
  `mechanism_solved`、`hint_opened`、`day_completed`；
- `SceneState` 只有契约中的四个字段：`flags`、`inventory`、`selected_item`、`solved_mechanisms`。
  提示进度与每机关尝试次数不在快照内，M2 可通过事件统计。

M1 的 Canvas 为 `sortingOrder = 0`；M2 的 HUD 请使用独立 Canvas、`sortingOrder = 10` 并保持
自己的 GraphicRaycaster。弹层打开时只需禁用 M1 输入（`SceneView.SetInputEnabled(false)`）。

## 如何新增一种机关

1. 先在 `00-shared-contracts.md` §6.3 增加类型与参数表，并同步 `MechanismParams` 的 DTO 字段；
2. 在 `SceneRuntime.IsAnswerCorrect`（或按类型的比较逻辑）实现判定；
3. 在 `SceneScriptValidator` 增加参数与答案校验；
4. 新建 `MechanismPanel` 子类，加入 `MechanismPanelFactory` 的 `switch`；
5. 把新 JSON 放进 `Assets/Resources/night_scripts/`，跑 `Validate Night Scripts` 与自测。

## P0 联机线接入步骤

1. **用 Unity 2022.3 LTS 打开本目录**（`unity/` 是完整工程，含 `Assets/Scenes/Main.unity` 与
   `Assets/PuzzleForge/ApiConfig.asset`）。
2. **填配置**：选中 `Assets/PuzzleForge/ApiConfig.asset`，在 Inspector 里填：
   - `Base Url`：本地 `http://127.0.0.1:8077`，线上填 HTTPS 域名；
   - `Api Key`：用 `unity-client` 角色的 Key（只含 `puzzle:read / session:write / profile:read / telemetry:write`）；
   - `Player Id`：测试期可用固定字符串，正式环境用账号 ID。
3. **打开场景**：`Assets/Scenes/Main.unity`，直接点 Play。
4. **（可选）重新生成场景**：菜单 `PuzzleForge > Setup Demo Scene`，会按代码重建场景与 UI。

> 场景是编辑器脚本 `Assets/Scripts/PuzzleForge/Editor/PuzzleForgeSceneSetup.cs` 生成的；
> 想改布局，改这个脚本再点一次菜单即可，不用手动拖节点。

### 与服务端的约定

| 行为 | 接口 | 说明 |
| --- | --- | --- |
| 开局 | `POST /v1/sessions` | 服务端按玩家评分选题，返回 5 道题的公开字段 |
| 提示 | `POST /v1/sessions/{id}/hints` | 三级递进，逐级累计扣分（20%/35%/45%） |
| 交卷 | `POST /v1/sessions/{id}/attempts` | 服务端判分、更新 Elo、返回反馈与下一题 |
| 埋点 | `POST /v1/events` | 客户端 15 秒批量上报一次，失败留在本地 |
| 档案 | `GET /v1/players/{id}/profile` | 评分、段位、连胜、偏好题材 |

### P0 设计取舍

- **不用 Newtonsoft**：`JsonUtility` 足够解析本项目 DTO，少一个依赖；代价是不支持字典与顶层数组，
  因此埋点 JSON 由 `StringBuilder` 手工拼装并转义。
- **客户端也实现 Elo**：只用于 UI 预测，最终判定仍以服务端为准。
- **离线优先**：会话与待提交答案写入 `PlayerPrefs`；WebGL 下 `Task.Delay` 不可用，
  重试退避需换成协程（`docs/09` 有说明）。
- **未包含美术资源**：界面为程序化剪影与 uGUI 占位。

## 注意

- 目标版本 **Unity 2022.3 LTS**（已在 2022.3.6f1 上编译通过、生成场景）。
- 脚本 `answer` 在客户端本地可见，这是共享契约声明的 P1 单人取舍；P2 可改为服务端 `/solve`。
- `ApiConfig.apiKey` 故意留空：正式 Key 属于机密，不应提交进仓库。
- `Assets/Scenes/Night1.unity`、`Assets/Scenes/Main.unity` 是编辑器脚本生成产物，可随时用菜单重建。
- WebGL 下 `Task.Delay` 不可用，P0 重试退避需换成协程（`docs/09` 有说明）。
