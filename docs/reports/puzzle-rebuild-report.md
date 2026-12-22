# 谜题重建 · 第一轮实现报告

| 项 | 值 |
| --- | --- |
| 日期 | 2026-12-22 |
| 对应研究 | [解谜设计研究：从找东西—开锁到推理—验证](../research/2026-12-22-puzzle-design-research.md) |
| 目标 | 把研究结论落地为可玩的游戏内谜题，而不是只改文案或调数值 |
| 范围 | Unity 夜间运行时、Night1 示例脚本、content 模板、M4 生成/校验链路 |
| 未包含 | 完整的并行谜题链、多房间化、推理向量自适应、随机生成镜阵布局 |
| 第二轮更新 | 多套镜阵与 tier 自动选关已补上，见 [第二轮报告](puzzle-layout-bank-report.md) |

## 1. 这一轮具体改了什么

### 1.1 新增 `mirror_light`：真正需要空间推理的 2D 机关

`mirror_light` 是一个网格光路谜题：光从 `start` 进入，经过每面镜片时按 `/` 或 `\` 反射，最终到达 `target`。玩家点击镜片旋转，光束路径实时更新，确认后提交。

| 位置 | 文件 | 作用 |
| --- | --- | --- |
| 后端求解/校验 | `server/app/nightgen/mirror.py` | 追踪光路、检查唯一解、校验参数 |
| 后端合成/校验 | `server/app/nightgen/compose.py`、`validate.py` | 支持 `mirror_light`；`answer` 必须让光到达终点；校验器检查唯一解 |
| 后端模板 | `server/app/nightgen/templates.py` | 允许新类型；允许模板用 `fixed_answer` 固定机关解 |
| Unity 数据模型 | `unity/Assets/Scripts/PuzzleForge/Night/SceneScriptModels.cs` | 增加 `mirror_light` 参数与 `clue` 字段 |
| Unity 求解 | `unity/Assets/Scripts/PuzzleForge/Night/MirrorLightSolver.cs` | 运行时光路追踪与唯一解计数 |
| Unity 面板 | `unity/Assets/Scripts/PuzzleForge/Night/MirrorLightPanel.cs` | 网格、镜片点击旋转、光束预览、确认/取消 |
| Unity 校验 | `unity/Assets/Scripts/PuzzleForge/Night/SceneScriptValidator.cs` | 新类型参数校验；答案命中目标、唯一解；`clue` 泄题检查 |
| 文档 | `content/mechanism-library.md`、`docs/work-packages/00-shared-contracts.md` | 机制、参数、交互与线索契约 |

当前固定镜阵：

- `lighthouse_hall_v1`：5×5 网格、5 面镜、均可旋转，唯一解；
- `night1` 示例：4×4 网格、3 面镜、唯一解。

### 1.2 把灯塔门厅的“符号锁开抽屉”改为“光路镜匣”

旧链：

```text
撬棍 → 工具箱 → 螺丝刀 → 潮汐图 → 符号便条 → 符号锁拿煤油 → 点灯 → 信号台
```

新链：

```text
撬棍 → 工具箱 → 螺丝刀 → 潮汐图拿灯芯 → 转动镜匣的光路拿煤油 → 点灯 → 信号台
```

| 文件 | 改动 |
| --- | --- |
| `unity/Assets/Resources/night_scripts/night1.json` | 移除符号便条；`drawer_lock` 改为 `mirror_light`；更新美术、文本、提示与奖励 |
| `content/templates/lighthouse_hall_v1.json` | 同一结构改为 `mirror_light`，使用 `fixed_answer`；删除未使用的符号变量与便条物品 |
| `content/mechanism-library.md` | 增加镜阵参数与规则 |
| `docs/10-游戏策划案-雾港灯塔.md`、`docs/11-无尽守夜策划案.md` | 同步第一夜与机制说明 |

这样，**第一个可玩夜景不再考“把便条抄进锁”，而考“把光路想通”**。同时移除了一条“答案直接写在便条上”的泄题链。

### 1.3 其他机关不再“答案只存在于 answer 字段”

在没有新美术资源和大量新 UI 的前提下，先生成可展示的变换线索：

| 机制 | 生成线索 | 玩法 |
| --- | --- | --- |
| `symbol_lock` | “锁旁图例：符号=数字” + “刻痕顺序：数字序列” | 玩家先把符号读成数字，再按序列输入 |
| `switch_sequence` | “闸旁图例：开关标签=符号” + “刻痕顺序：符号序列” | 玩家先把符号翻回开关颜色/标签 |
| `slider` | “从最小值向上 N 格 / 从最大值向下 N 格” | 玩家用相对端点做一步算术 |
| `mirror_light` | 无文本线索 | 谜面就是网格光路本身 |

实现位置：`server/app/nightgen/clues.py`。生成的线索写入 `Mechanism.clue`，Unity 面板会在说明下方展示；校验器拒绝 `clue` 直接包含完整答案串。

这一步解决的是研究中的“线索 → 变换 → 答案”缺口：所有现有模板生成的符号锁、开关、滑块，现在至少需要一步映射或算术，而不是找一张纸条原样抄写。

### 1.4 线索/提示文案调整

为了让 hint 不再直接替玩家做题，以下提示改为教“使用图例/换算”：

- `tool_room_v1`：图例 + 刻痕；
- `stairwell_v1`：位置顺序 → 图例 → 颜色；
- `tide_room_v1`：从端点起算的格数；
- `power_room_v1`：符号盘/闸面各自的图例；
- `signal_room_v1`：频率盘相对刻度和两套图例。

具体改动见各模板的 `texts.hint_2` / `texts.hint_3`。

## 2. 验证

### 2.1 后端

```text
cd server
python -m pytest
107 passed
```

新增覆盖：

- `mirror_light` 为唯一解；
- `lighthouse_hall_v1` 生成的答案能到达目标，布局唯一；
- 非镜阵机制都生成了线索；
- 线索不直接包含完整答案；
- 既有 6 个模板的离线生成与 M3 Run 链路仍通过。

### 2.2 Unity（隔离副本，避免占用正在打开的编辑器）

| 验证 | 结果 |
| --- | --- |
| `NightScriptValidationMenu.ValidateNightScriptsBatch` | 2 个夜间脚本，0 errors |
| `NightRuntimeSelfTests.RunAll` | PASS，105 assertions |
| `NightViewSmokeTests.RunAll` | PASS，33 assertions（含镜阵面板与可点击性检查） |
| `NightPlayModeSmokeTests.RunBatch` | PASS，28 assertions（真实 Play Mode 走完 Night1） |
| `RunSelfTests.RunAll` | PASS，269 assertions |
| `RunPlayModeSmokeTests.RunBatch` | PASS，72 assertions |

Unity 工程本身仍用 `Night1.unity` 与 `Resources/night_scripts/night1.json` 作为第一夜；打开场景即可看到新镜阵。

## 3. 明确还没做好的部分

这一轮是“可玩的纵向切片”，不是完整重做：

1. ~~**镜阵布局是固定的**~~：第二轮已改为 tier 布局库（每 tier 4 套）与 Night1 变体目录，见 [第二轮报告](puzzle-layout-bank-report.md)。镜阵布局仍由人工/离线固定，AI 不会自由发明镜阵。
2. **仍是单房间单主链**：研究里建议的“编织型/中心辐射”谜题链尚未实现；这一轮只是把链上的一个锁换成了推理机关。
3. **难度档位还没有完整向量化**：`tier` 仍主要由机制数、干扰项、时长等驱动；推理深度等维度还没接入自适应算法。
4. **线索只在机关面板展示**：还没有“守夜手记/线索墙”；场景线索和机关线索之间的收集关系仍较简单。
5. **部分旧模板仍保留通用文本线索**：`texts` 中关于“刻痕/旧纸/日志”的描述不总是与新生成的图例严格对应，后续应统一为模板化的线索卡。
6. **失败成本尚未改革**：`DayScore` 仍然惩罚错误、速度和提示。它会在试玩中压制试验；需要下一轮单独设计“首次尝试/探索不扣分”的评分版本。

## 4. 建议的下一步

按研究中的优先级，建议下一轮先做：

1. 为 `mirror_light` 增加 2–3 个手工验证的布局变体，按 tier 选择；
2. 把“单房间编织型”做进一个模板：2 条线索线、1 个主机关、1 个可选支线；
3. 加入“守夜手记”，至少能回看已发现线索与图例；
4. 调整评分：首次机关尝试不扣分，提示仍按层级记分；
5. 用 5–8 名试玩者测试 Night1 + 灯塔生成脚本，重点观察“猜中率”“提示类型”和“这题是在想还是在找”。
