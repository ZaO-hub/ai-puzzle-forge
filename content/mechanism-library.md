# 机关库（M5）

> 与 SceneScript v1（共享契约 §6.3）和 M1 运行时一致。M4 composer 只会生成以下三种 P1 机关，
> 不生成自由代码或新机制类型。

## 1. symbol_lock（符号锁）

- **params**：`{"slots": 3, "symbols": ["○","△","□","◇"]}`
- **answer**：长度 = slots 的符号数组，符号必须在 `symbols` 域内。
- **交互**：点击每一位循环切换，确认 / 取消。
- **模板变量**：`symbols.set` 为符号域，`symbols.order` 为长度 3、不重复、取子集的答案。
- **提示方向**：便条 / 刻痕 / 潮汐表上的符号顺序；hint 1–2 不直接写出完整答案。
- **难度**：3 位循环空间（4^3 = 64 种），适合 tier 1–6。
- **泄题规则**：intro 与前两条 hint 不得出现完整答案串；单字符符号不强制。

## 2. switch_sequence（拉闸顺序）

- **params**：`{"switches": [{"id":"a","label":"红"}, ...], "length": 3}`
- **answer**：开关 id 顺序数组，长度 = length，元素必须来自 `switches`。
- **交互**：依次扳动开关，错误自动复位。
- **模板变量**：`switches.order` 为长度 3、不重复的顺序；`switches` 定义固定 id 与颜色/标签。
- **提示方向**：刻痕、接线图、日志页脚的顺序提示；hint 3 可给出开头或完整顺序的一半。
- **难度**：3 个开关全排列 6 种；tier 2–6 常用。

## 3. slider（刻度 / 滑块）

- **params**：`{"min": 0, "max": 8, "step": 1, "label": "刻度", "unit": ""}`
- **answer**：数值字符串（如 `"4"`），数值比较，需落在 min..max。
- **交互**：拖动或点击加减后确认。
- **模板变量**：`numbers.<name>` 为整数槽位，取值范围与 params 的 min/max 一致。
- **提示方向**：潮汐表、仪表刻度、频率表；hint 2 给出范围，hint 3 给出目标附近。
- **难度**：空间 = (max-min)/step + 1，建议 5–11 个刻度。

## 4. 观察类热点（非机关）

- `kind = "inspect"`，没有 effect 或只有提示消息；计入 DayScore 的 I（调查）分量。
- 模板可包含固定观察热点（如暗格、空抽屉、灯光光晕、信号光束），composer 也会按
  `tier_params.distractors` 从 `distractor_pool` 生成若干干扰 inspect 热点。
- 干扰热点不计入完成度，也不阻断解法，只增加调查完成度分母。

## 5. 组合原则（模板作者约定）

1. 机关奖励通过 `reward.flags` / `reward.items` 推进道具链，不要绕过 `item_graph`；
2. 所有 `requires` 引用的 flag 必须由之前某个热点 effect 或机关 reward 产生；
3. 最终 `goal` 只能由最后一个 `use_target` 规则的 `goal` 字段产生；
4. 道具链必须是单向无环的（M4 BFS 会检查 goals 可达与必需依赖不死锁）；
5. 每种机关在模板中至少对应一个 `hotspot_slots`（`kind=mechanism`）；一个脚本可以有多个机关，
   但必须都在 `item_graph` / `solution_skeleton` 中体现。
