# 工作包 M1 · 场景引擎通用化（Unity 客户端）

| 项 | 值 |
| --- | --- |
| 编号 | M1（阶段 A） |
| 角色 | Unity 客户端 |
| 依赖 | `00-shared-contracts.md`（SceneScript v1） |
| 下游 | M2（周目/UI）、M4（生成脚本）、M6（沙盒） |
| 预估 | 3–4 人日 / 约 250–400k 开发 token |
| 现状起点 | `Assets/Scripts/PuzzleForge/Night/Night1Controller.cs`（硬编码原型，已移除）、`HotspotBehaviour.cs`、`UiSprites.cs`、`Assets/Scenes/Night1.unity` |

> **状态（2026-12-21）：M1 已验收通过，SceneScript 运行时已冻结并移交给 M2。**
> 交接文档见 [`M1-to-M2-handoff.md`](M1-to-M2-handoff.md)。

---

## 1. 目标

把第一夜原型里的**硬编码流程**，改造成由 `SceneScript v1` 数据驱动的通用运行时：

- 运行时从 JSON 加载场景，不再为某一夜写专用代码；
- 支持多房间切换、热点、物品、三种机关（symbol_lock / switch_sequence / slider）、条件—效果规则、目标判定、提示、开场/结局叙事；
- 对外暴露状态快照与事件流，供 M2 做周目、结算、埋点；
- 将第一夜迁移成 `night1.json`，行为与现原型等价；
- 本地校验器 + 编辑器菜单，能一键校验脚本。

**不在范围**：周目/周期/灯油/结局（M2）、后端与埋点上传（M2/M3）、AI 生成（M4/M6）、美术与音效。

---

## 2. 输入契约（详见 00 §6）

- `SceneScript v1` 字段与语义：`rooms[].hotspots[]`、`items[]`、`mechanisms[]`、`goals[]`、`narrative{}`、`meta{}`、`rect` 归一化坐标（左上原点）、`effects` 操作集、`use_target` 的 `rules` 匹配规则。
- 坐标约定：`rect = [x, y, w, h]`，相对 1920×1080 场景区，左上为 (0,0)，右下 (1,1)。
- P1 约定：脚本 **包含** `mechanisms[].answer`，客户端本地判定（单人游戏）；字段由 M3 负责返回。

---

## 3. 详细工作项（WBS）

### T1 · DTO 与脚本加载

- 新建 `Assets/Scripts/PuzzleForge/Night/SceneScriptModels.cs`：`[Serializable]` 类覆盖 00 §6 全部字段（`SceneScript`、`Room`、`Hotspot`、`Rule`、`Effect`、`ItemModel`、`Mechanism`、`Narrative`、`MetaModel`）。
- 约束：`JsonUtility` 友好——不使用 `Dictionary`、`null` 判空请用长度/空串；字段名与 JSON 完全一致（snake_case）。
- 加载器：`SceneScriptLoader.LoadFromResources("night_scripts/night1")`、`LoadFromJson(string)`；提供 editor 模式从文件路径加载。
- 验收：`night1.json` 能完整反序列化，字段无丢失（提供自检菜单打印关键数量）。

### T2 · 状态与规则引擎

- 新建 `SceneState`（flags、inventory、selected_item、solved_mechanisms）、`SceneRuntime`。
- `SceneRuntime` 提供：`Load(script)`、`Snapshot()`、`Restore(state)`、`Reset()`、`OnEvent`、`Completed`。
- 实现 00 §6.2 的全部 effect：`give_item` / `consume_item` / `consume_selected` / `set_flag` / `clear_flag` / `message`。
- 实现 `use_target` 的 `rules` 匹配：按顺序第一条 `requires/forbids/accepts` 全满足的规则生效；无匹配时有选中道具用 `reject_message`，否则 `message`。
- 可见性：热点级 `requires/forbids` 控制显示与可点；状态变化后实时刷新。
- 目标判定：`goals` 全部置位 → `Completed = true`，触发 `day_completed` 事件（一次）。
- 验收：用一组 JSON 规则用例覆盖"选中/未选中/已开/未开"四种分支。

### T3 · 场景渲染与交互

- 新建 `SceneView`（可沿用 `Night1Controller` 的 Build 方法，但输入改为 SceneScript）：
  - 1920×1080 Canvas + CanvasScaler（已有）；背景 `UiSprites.VerticalGradient` + 房间剪影（按 `background` 枚举绘制：`lighthouse_hall` / `tool_room` / `tide_room` / `stairwell` / `power_room` / `signal_room`，程序化剪影占位）；
  - 热点：按 `rect` 转 anchoredPosition；`visual.shape` 为 `rect`/`circle`/`glyph`，带 `color`/`rotation`/`glyph`；标签用深色描边；支持 `visual.parts[]` 多部件程序化造型（含 `glow` 原语），`night1.json` 用其还原旧原型物体；
  - 悬停高亮/缩放（复用 `HotspotBehaviour`）；
  - 多房间：房间切换控件（页签或左右箭头），房间内状态共享；
  - 物品栏（最多 5 格）、消息栏、提示按钮（`narrative.hints` 三级）、开场弹层（`narrative.intro`）、记忆/结局弹层（`narrative.memory`/`outro`）。
- 事件：点击、拾取、使用、机关尝试/成功、提示、完成 → 统一 `SceneEvent`（00 §8）。
- 验收：加载不同 JSON 即可渲染不同场景，无需改代码。

### T4 · 三种机关面板

- `MechanismPanel`（接口/基类）+ 实现：
  - `SymbolLockPanel`：slots 位符号循环切换，确认/取消；
  - `SwitchSequencePanel`：依次扳动开关，错误复位；
  - `SliderPanel`：最小/最大/步进，确认。
- 交互：确认时比对 `answer`（字符串数组或数值字符串）；正确 → 应用 `reward` 并记录已解；错误 → 显示 `reject_message` 并累计错误次数（供事件上报）。
- 验收：三种机关都能被脚本配置并用正确/错误答案验证。

### T5 · 第一夜数据化

- 产出 `Assets/Resources/night_scripts/night1.json`（按 00 §6 复刻现有第一夜的 6 步流程、3 级提示、两段叙事）。
- 新增 `NightSceneBootstrap`（挂在 Night1 场景）：`LoadFromResources("night_scripts/night1")` 并启动运行时；`Night1Controller` 退场（保留文件亦可，但不得再被场景使用）。
- `PuzzleForgeSceneSetup.BuildNightScene()` 改为创建 `NightSceneBootstrap` + Camera + EventSystem（菜单 `PuzzleForge > Setup Night 1 Scene`）。
- 验收：打开 `Assets/Scenes/Night1.unity` 点 Play，流程与旧原型一致。

### T6 · 本地校验器 + 编辑器菜单

- `SceneScriptValidator`（编辑器/运行时可用）：引用完整性（item/flag/机制/房间）、`rect` 范围、`answer` 合法性、状态 BFS 可达性（用 answer 求解）、泄题检查（intro/hints[0..1]）。
- 编辑器菜单：`PuzzleForge > Validate Night Scripts`（扫描 `Resources/night_scripts/`，输出报告）。
- 验收：`night1.json` 0 错误；故意构造的错误脚本能报出明确错误。

### T7 · 回归与文档

- `unity/README.md` 更新：如何替换脚本、如何加新机制、字段说明指向 00。
- 自检：编译（Unity 2022.3.6f1 batchmode）、第一夜全流程手动回归、状态快照恢复、多房间切换。

---

## 4. 交付物清单

| 文件 | 说明 |
| --- | --- |
| `Night/SceneScriptModels.cs` | SceneScript v1 DTO |
| `Night/SceneScriptLoader.cs` | 加载 |
| `Night/SceneRuntime.cs` | 状态/规则/目标/事件 |
| `Night/SceneView.cs` | 场景渲染/物品栏/消息/提示/弹层 |
| `Night/MechanismPanel*.cs` | 三种机关面板 |
| `Night/NightSceneBootstrap.cs` | 第一夜场景入口 |
| `Assets/Resources/night_scripts/night1.json` | 数据化后的第一夜 |
| `Night/SceneScriptValidator.cs` | 本地校验器 |
| `Editor/PuzzleForgeSceneSetup.cs`（修改） | 菜单与场景生成 |
| `Assets/Scenes/Night1.unity`（重建/修改） | 第一夜场景 |
| `unity/README.md`（修改） | 使用说明 |

---

## 5. Definition of Done

- [x] Unity 2022.3.6f1 batchmode 编译通过（0 error）
- [x] `Night1.unity` 直接 Play 可完整通关（撬棍→工具箱→螺丝刀→潮汐图→灯芯/便条→符号锁→煤油→灯→提灯→信号台）
- [x] 任意新 JSON 脚本无需改代码即可运行；示例可含多房间 + switch_sequence/slider
- [x] `SceneEvent` 覆盖全部交互类型；`Snapshot/Restore` 可用
- [x] 本地校验器对 `night1.json` 报告 0 错误；对坏脚本能定位问题
- [x] 代码中不再有"第一夜专用"的状态分支（`Night1Controller` 的硬编码逻辑移除）
- [x] 文档更新
- [ ] 提交说明引用 M1（当前环境无 `git` CLI，未生成提交；由集成方提交时引用 M1 与交接文档）

验收证据（2026-12-21）：编译 0 error；脚本校验 2 个文件 0 error / 0 warning；Runtime 自测 100 项、
View 冒烟 32 项、Play Mode 第一夜全流程 28 项断言通过。日志见 `unity/Logs/m1-handoff-*.log`。

---

## 6. 手动测试用例

1. 第一夜正常通关；2. 未拿撬棍点工具箱（应提示"锈死了"）；3. 用错道具点工具箱；4. 机关输错/输对；5. 提示 3 级；6. 开场弹层；7. 完成目标后记忆弹层；8. 从 Snapshot 恢复继续；9. 多房间脚本下房间切换；10. 校验器扫描。

---

## 7. 风险与注意事项

| 风险 | 对策 |
| --- | --- |
| `JsonUtility` 不支持字典/多态/可空，字段与契约不一致 | 严格按 00 §6 建模；不加额外字段；用数组表达列表；加载后自检缺省值 |
| 规则匹配歧义（多条 rule 同时满足） | 按顺序取第一条；文档写清；测试用例覆盖 |
| 坐标/缩放导致热点错位 | 统一归一化坐标系；用 1920×1080 参考分辨率；`rect` 中心换算公式写入代码注释 |
| 热点随状态隐藏后点击穿透 | 隐藏用 `SetActive(false)`；高亮子物体随父级隐藏 |
| 状态与 UI 不同步 | 任何 effect 后调用 `RefreshView()`；只改 `SceneState` 再刷新 |
| 机关答案本地可见（P1 取舍） | 已在 00 声明；P2 可由 M3 提供 `/solve` |

---

## 8. 给 M2 的交接说明

- 正式交接文档：[`M1-to-M2-handoff.md`](M1-to-M2-handoff.md)（接口清单、事件→埋点映射、metrics 口径、快照/提示限制、集成示例）。
- M2 的 `RunSceneBootstrap` 使用 `SceneRuntime` + `SceneView` 组合，不复用 `Night1.unity`；
  `NightSceneBootstrap` 只服务单夜回归。
- M2 只调 `SceneRuntime` / `SceneView` 的公开接口（`Load`、`OnEvent`、`Snapshot`、`Restore`、
  `Completed`、`RequestHint` 等），不直接改场景内部。
- 事件映射见 00 §8 与交接文档 §3；M2 负责把 `SceneEvent` 映射成埋点事件并汇总每日 metrics。
- 记分/灯油/周期/结局全部以 M3（或 Mock）响应为准，M1/M2 不自行计算。
- M2 的 HUD 用独立 Canvas（`sortingOrder = 10`）叠在 M1 Canvas（`sortingOrder = 0`）之上；
  弹层打开时调 `SceneView.SetInputEnabled(false)`；由 M2 接管提示/放弃时调
  `SceneView.SetBottomActionButtonsVisible(false)`，避免 M1 本地重开绕过 RunController；
  M2 使用自己的 DaySummary 时调 `SceneView.SetNarrativeEndingEnabled(false)` 禁用 M1 自动结局弹层。
