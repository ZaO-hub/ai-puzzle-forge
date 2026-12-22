# 机关库（M5）

> 与 SceneScript v1（共享契约 §6.3）和 M1 运行时一致。M4 composer 目前生成以下四种机关，
> 不生成自由代码或新机制类型。

## 1. symbol_lock（符号锁）

- **params**：`{"slots": 3, "symbols": ["○","△","□","◇"]}`
- **answer**：长度 = slots 的符号数组，符号必须在 `symbols` 域内。
- **交互**：点击每一位循环切换，确认 / 取消。
- **模板变量**：`symbols.set` 为符号域，`symbols.order` 为长度 3、不重复、取子集的答案。
- **提示方向**：composer 生成“锁旁图例（符号=数字）+ 数字编码顺序”；场景文本只作补充。hint 1–2 不直接写出完整答案。
- **难度**：3 位循环空间（4^3 = 64 种），适合 tier 1–6。
- **泄题规则**：intro 与前两条 hint 不得出现完整答案串；单字符符号不强制。

## 2. switch_sequence（拉闸顺序）

- **params**：`{"switches": [{"id":"a","label":"红"}, ...], "length": 3}`
- **answer**：开关 id 顺序数组，长度 = length，元素必须来自 `switches`。
- **交互**：依次扳动开关，错误自动复位。
- **模板变量**：`switches.order` 为长度 3、不重复的顺序；`switches` 定义固定 id 与颜色/标签。
- **提示方向**：composer 生成“闸旁图例（开关标签=符号）+ 符号编码顺序”；hint 3 教玩家如何做映射，不直接给颜色顺序。
- **难度**：3 个开关全排列 6 种；tier 2–6 常用。

## 3. slider（刻度 / 滑块）

- **params**：`{"min": 0, "max": 8, "step": 1, "label": "刻度", "unit": ""}`
- **answer**：数值字符串（如 `"4"`），数值比较，需落在 min..max。
- **交互**：拖动或点击加减后确认。
- **模板变量**：`numbers.<name>` 为整数槽位，取值范围与 params 的 min/max 一致。
- **提示方向**：composer 生成“从最小值向上 N 格 / 从最大值向下 N 格”的相对刻度；hint 2 教方法，不直接报数。
- **难度**：空间 = (max-min)/step + 1，建议 5–11 个刻度。

## 4. mirror_light（光路镜阵）

- **params**：
  ```json
  {
    "cols": 5,
    "rows": 5,
    "start": {"row": 0, "col": 0, "dir": "E"},
    "target": {"row": 0, "col": 4},
    "mirrors": [
      {"id": "m1", "row": 0, "col": 1, "label": "镜 1"},
      {"id": "m2", "row": 0, "col": 2, "label": "镜 2"}
    ]
  }
  ```
- **answer**：按 `mirrors` 顺序的 `/` 或 `\\` 数组。
- **交互**：点击镜片在 `/` 与 `\\` 之间旋转；光束路径实时显示；确认提交。Unity 面板用真实线段画光路，镜片做旋转动画，命中时目标有脉冲光晕，错误确认时短暂闪红。
- **起点/终点**：`start.dir` 为 `N/E/S/W`；光束到达 `target` 即成功。
- **难度**：网格大小、镜片数量、路径长度和分叉；判定递归/循环在 49 格内处理。
- **校验**：起点/终点/镜片均在网格内；镜片不重叠且不占据起点/终点；答案必须命中目标，且布局只有唯一解。
- **提示方向**：可直接展示光路；提示只给“光从哪来、目标在哪、哪面镜片应该先转”。不要直接给答案数组。
- **模板**：单个机关可用 `fixed_answer`；多套布局用 `layout_bank`。`lighthouse_hall_v1` 的 tier 1/2/3 各有 4 套布局（3/4/5 面镜），`selector_ref = numbers.mirror_layout`，composer 按当前 tier 选组、按 selector 轮转，回退到组内最近 tier。
- **Unity 示例**：`night_catalogs/night1.json` 的 `variants` 列出 4 个 tier 1 的 Night1 变体，`NightSceneBootstrap` 每次启动随机选一套；`entries` 另有 tier 2–6 变体（4/5/6/7/8 面镜），由 Mock Run 按当前 tier 选择。显式加载具体变体不会套用变体目录。
- **AI 边界**：AI 负责为镜阵提供主题和文本，不负责自由发明新布局；新布局需先经过求解器和试玩。当前布局库由人工/离线搜索生成并固定。

## 5. 逻辑线索（clue）

- `Mechanism.clue` 是可选的 `string[]`，由生成器在合成阶段派生并在机关面板中展示：
  - `symbol_lock`：图例（符号=数字）+ 经数字编码的顺序；
  - `switch_sequence`：图例（开关标签=符号）+ 经符号编码的顺序；
  - `slider`：相对端点的刻度指令（从最小值向上 N 格 / 从最大值向下 N 格）；
  - `mirror_light`：不生成文本线索，谜面就是光路本身。
- 线索不能是答案原文；校验器会检查 `clue` 不得包含完整的连接答案。
- **线索卡**是另一层：`SceneScript.clues[]` 保存 `{id,title,text,source,mechanism_id}`；`mechanism_id` 指向需要它的机关，热点 effect 用 `add_clue` 收集到本夜手记。模板可用 `clue_slots` 把 `symbol_lock` / `switch_sequence` 的一条派生线索拆成独立卡片，再用 `show_clue=false` 隐藏机关面板里的同内容线索。没有机关引用、无法收集或和面板线索重复的卡片会被校验器拒绝。
- `signal_room_v1` 现在演示两条汇合线索：值班守则提供符号图例，航海日志残页提供数字顺序；两条都在手记里才能解出符号盘。`tool_room_v1` 用工作台接线图（图例）和墙角刻痕（顺序）推导拉闸顺序；`example_multirooms` 把闸刀顺序和阀门刻度拆到两个热点。
- 这正是当前项目对研究文档“线索 → 变换 → 答案”的最小实现：先补上变换层，再用镜像谜题补充空间推理。

## 6. 观察类热点（非机关）

- `kind = "inspect"`，没有 effect 或只有提示消息；计入 DayScore 的 I（调查）分量。
- 模板可包含固定观察热点（如暗格、空抽屉、灯光光晕、信号光束），composer 也会按
  `tier_params.distractors` 从 `distractor_pool` 生成若干干扰 inspect 热点。
- 干扰热点不计入完成度，也不阻断解法，只增加调查完成度分母。

## 7. 谜题库与房间分布（Puzzle Bank）

- 题库文件：`content/puzzle-bank.json`；使用说明：`content/puzzle-bank.md`。
- 当前 10 / 100 道，覆盖 6 个难度档和 4 种机关类型；每道题都带
  `difficulty`、`rooms`、`hint_ladder`、`failure_modes` 和
  `design{catch, assumption, revelation, decoy, inspiration, ...}`。
- 房间不再拥有谜题：`room_profiles` 只定义默认题位数；抽题时按
  `player_level/tier`、`room`、`mechanism_type` 过滤，排除最近用过的题，
  并优先抽不同机关类型。
- 实时生成 `generate_for_run` 已接入题库：按当前 tier 和房间抽题；
  带线索卡（`clue_slots.from_mechanism`）或 `show_clue=false` 的机关槽位保持原类型，
  其余槽位可以换成房间支持的其他类型；奖励链和热点依赖仍由模板控制。
- 抽取接口：`GET /v1/puzzle-bank`、`GET /v1/puzzle-bank/draw`、
  `GET /v1/puzzle-bank/rooms/{room}/distribution`。
- 达到 100 道之前仍以现有 4 种机关为主，不在运行时自由发明新布局；
  新题必须先过参数校验（镜阵另有唯一解求解器）才能入池。

## 8. 组合原则（模板作者约定）

1. 机关奖励通过 `reward.flags` / `reward.items` 推进道具链，不要绕过 `item_graph`；
2. 所有 `requires` 引用的 flag 必须由之前某个热点 effect 或机关 reward 产生；
3. 最终 `goal` 只能由最后一个 `use_target` 规则的 `goal` 字段产生；
4. 道具链必须是单向无环的（M4 BFS 会检查 goals 可达与必需依赖不死锁）；
5. 每种机关在模板中至少对应一个 `hotspot_slots`（`kind=mechanism`）；一个脚本可以有多个机关，
   但必须都在 `item_graph` / `solution_skeleton` 中体现。
