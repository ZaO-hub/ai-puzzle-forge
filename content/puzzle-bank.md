# 机关谜题库（Puzzle Bank）

> 文件：`content/puzzle-bank.json` · 当前 **10 / 100** 道 · 难度 1–6 档（与 `tier` 一致）
> 目标：房间只提供容器，谜题按玩家等级从题库抽取；同一房间可以获得不同题目、不同机关类型和不同难度组合。

## 1. 为什么把谜题从房间里拆出来

旧版 6 个模板各自绑定一个房间和一种机关（门厅永远镜阵、工具间永远拉闸）。这有两个问题：

1. 玩家第二次进入同一个房间时，看到的是同一道题；
2. 生成器只能靠“换模板”换题，而模板数量远小于谜题数量。

谜题库把“这道题怎么解”从“这个房间长什么样”里拆出来：

- **房间**：`lighthouse_hall` / `tool_room` / `tide_room` / `stairwell` / `power_room` / `signal_room`，负责背景、热点、道具链和奖励；
- **谜题**：`id`、机关类型、难度、参数、答案、提示阶梯、设计合同（catch / assumption / revelation）；
- **分布**：一个房间在同一玩家等级下可以抽到 1–4 道不同的题，并优先覆盖不同的机关类型。

因此，`lighthouse_hall` 的同一束光可以是镜阵，也可以是一段符号密码；工具间和配电间也能在保留原有道具链的前提下换成别的题。

## 2. 当前 10 道题

| # | id | 名称 | 机关 | 难度 | 适配房间 | 玩家要过的关（Aha） | 案例参照 |
| ---: | --- | --- | --- | ---: | --- | --- | --- |
| 1 | `pb_mirror_first_light` | 第一束光 | `mirror_light` | 1 | 门厅 / 信号室 / 楼梯间 | 光路是一条链，从目标倒推最后一面镜 | Monument Valley、Gorogoa |
| 2 | `pb_switch_lantern_order` | 点灯顺序 | `switch_sequence` | 1 | 门厅 / 工具间 / 楼梯间 | 灯名先换成符号，再读符号序 | The Witness、Rusty Lake |
| 3 | `pb_slider_tide_gauge` | 潮汐刻度 | `slider` | 2 | 门厅 / 潮汐室 / 配电间 | 相对端点的步数 × 步长，不是直接读数 | Golden Idol、Obra Dinn |
| 4 | `pb_symbol_bell_code` | 铜钟密码 | `symbol_lock` | 2 | 门厅 / 信号室 / 工具间 | 符号编号与钟沿顺序相反 | The Witness、Gorogoa |
| 5 | `pb_mirror_harbor_beacon` | 港口的回光 | `mirror_light` | 3 | 门厅 / 信号室 / 楼梯间 / 潮汐室 | 必须先远离目标绕行，长路径是唯一解 | The Witness、Monument Valley |
| 6 | `pb_switch_circuit_chain` | 电流回路 | `switch_sequence` | 3 | 门厅 / 配电间 / 楼梯间 / 工具间 | 金属活动性不是规则，图例到符号才是 | Baba Is You、Rusty Lake |
| 7 | `pb_symbol_sextant_code` | 六分仪密码 | `symbol_lock` | 4 | 门厅 / 信号室 / 配电间 / 潮汐室 | 四个编号四个符号，反向编号同时占工作记忆 | Obra Dinn、Golden Idol |
| 8 | `pb_slider_deep_current` | 深海流速 | `slider` | 4 | 门厅 / 潮汐室 / 配电间 / 信号室 | “格”是步长，向下三格是 100−3×5 | Machinarium、The Witness |
| 9 | `pb_switch_storm_route` | 风暴航线 | `switch_sequence` | 5 | 门厅 / 信号室 / 楼梯间 / 配电间 | 五盏灯只扳四次，先排除从未出现的干扰灯 | Baba Is You、Obra Dinn |
| 10 | `pb_mirror_abyss` | 雾潮下的回廊 | `mirror_light` | 6 | 门厅 / 信号室 / 配电间 / 楼梯间 | 7×7 八镜全部必需，长回环后从右下进入目标 | The Witness、Monument Valley |

分布：镜阵 3、拉闸 3、符号锁 2、刻度盘 2；每档至少 1 道，1–4 档各有 2 道。所有镜阵都通过唯一解求解器；所有非镜阵题都有派生线索，线索不直接写出完整答案。

## 3. 一条谜题记录

```json
{
  "id": "pb_switch_storm_route",
  "title": "风暴航线",
  "mechanism_type": "switch_sequence",
  "difficulty": 5,
  "estimated_seconds": 150,
  "rooms": ["lighthouse_hall", "signal_room", "stairwell", "power_room"],
  "params": {
    "length": 4,
    "switches": [
      {"id": "jia", "label": "甲"},
      {"id": "yi", "label": "乙"},
      {"id": "bing", "label": "丙"},
      {"id": "ding", "label": "丁"},
      {"id": "wu", "label": "戊"}
    ]
  },
  "answer": ["ding", "jia", "wu", "yi"],
  "hint_ladder": [
    {"level": 1, "kind": "direction", "text": "..."},
    {"level": 2, "kind": "relation", "text": "..."},
    {"level": 3, "kind": "one_step", "text": "..."}
  ],
  "design": {
    "family": "选择 / 排序",
    "aha_type": "排除 / 交集",
    "operators": ["selection", "symbol_mapping", "sequential_execution"],
    "catch": "...",
    "assumption": "...",
    "revelation": "...",
    "decoy": "...",
    "inspiration": "Baba Is You ... Obra Dinn ...",
    "difficulty_reason": "..."
  },
  "tags": ["switch", "selection", "elimination"],
  "failure_modes": ["把五盏灯全部排进顺序", "没有发现未出现的干扰灯"]
}
```

字段说明：

- `mechanism_type`：目前沿用场景引擎已支持的 4 种机关；新类型必须先补运行时/求解器，再进题库。
- `difficulty`：1–6，与玩家当前 `tier` 一一对应。低档考“看懂规则”，高档考“变换次数、约束整合和干扰项排除”，不是单纯加锁。
- `params` / `answer`：就是 SceneScript 的机关参数和答案，抽中后可以直接落进机关槽位。
- `hint_ladder`：L1 方向、L2 关系、L3 一步；L1/L2 不得出现完整答案。
- `design`：每道题都必须写清 catch（冲突）、assumption（自然但错误的假设）、revelation（可复用的领悟）、decoy（诱饵）和案例参照。这是“优秀谜题案例”门槛，不是文案装饰。
- `failure_modes`：至少两种可区分的失败原因，用来决定错误反馈和提示层级。
- `tags`：检索用；`rooms` 只放主题上成立、且机关容器能承载的房间。

## 4. 房间分布

`room_profiles.<room>.slot_count` 是默认抽题数。当前门厅、潮汐室、楼梯间、配电间、信号室默认 2 题，工具间默认 1 题。

在同一房间、同一玩家等级下：

- 先取难度**恰好等于**玩家等级的题；
- 在题目足够时优先覆盖**不同机关类型**（`diversify=true`）；
- 题目不足时，才按最近难度补位（`fallback=true`）；返回结构里的 `exact_difficulty`、`shortfall` 会明确标记，不会假装是同级题；
- `exclude` 里的题会尽量避开；如果整个池子都被排除，才会复用，并用 `reused_excluded=true` 标出。

因此同一个 `lighthouse_hall` 可以在不同周目/不同等级抽到：

- 1 档：镜阵 + 拉闸；
- 2 档：刻度盘 + 符号锁；
- 3 档：镜阵 + 拉闸；
- 4 档：符号锁 + 刻度盘；
- 5/6 档：当前各只有 1 道，补齐 100 题后恢复 2 题。

## 5. 抽取算法

`PuzzleBank.draw`（`server/app/puzzle_bank.py`）是纯函数式、可复现的：

1. 过滤：`difficulty`、`room`、`mechanism_type`；
2. 排序：`sha256(seed + ":" + puzzle_id)` 作为稳定伪随机序，相同 seed 必得相同结果；
3. 排除：先移除 `exclude_ids`；
4. 选择：精确难度优先；`diversify=true` 时先一轮一类型，再补同类型；
5. 回退：只有精确池不足且 `fallback=true` 才按最近难度补齐；如果连未排除的池子都耗尽，允许复用并显式标 `reused_excluded=true`。

不传 `seed` 时用随机 seed；生成器会从 `run_id + day + tier + template + slot` 派生 seed，因此同一 pending 日重复请求仍稳定。

## 6. API 与 CLI

需要 `puzzle:read` scope。

```bash
# 题库总览 / 过滤
curl -s "http://127.0.0.1:8077/v1/puzzle-bank?player_level=3&room=lighthouse_hall" \
  -H "X-API-Key: $KEY"

# 按玩家等级抽题（推荐正式调用）
curl -s "http://127.0.0.1:8077/v1/puzzle-bank/draw?player_level=3&room=lighthouse_hall&count=2&seed=demo" \
  -H "X-API-Key: $KEY"

# 抽一个房间的默认分布
curl -s "http://127.0.0.1:8077/v1/puzzle-bank/rooms/lighthouse_hall/distribution?player_level=4" \
  -H "X-API-Key: $KEY"
```

命令行：

```bash
cd server
python -m app.cli puzzle-bank                         # 校验并输出 10/100 摘要
python -m app.cli puzzle-bank --level 3 --room lighthouse_hall --count 2 --seed demo
```

## 7. 接入实时生成

`NightgenService.generate_for_run` 已经把谜题库接到按需生成：

- 模板和奖励链仍由人工模板控制；
- 每个机关槽位按 `room` + 玩家当前 `tier` 抽题，强制 `fallback=false`，不会把高/低档题混进当前夜；
- 会读取 `used_puzzle_ids`，尽量不在同一周目重复同一道题；
- **带线索卡的机关槽位，以及 `show_clue=false` 的槽位，保持原类型**（否则 `from_mechanism` 的线索卡文本无从派生，或在面板里没有可读线索）；
- 不带线索卡的槽位允许换成房间支持的其他机关类型，热点文字改成抽中谜题的 `title`；
- 模板里的奖励、热点依赖和 BFS 可达性不变；
- 生成脚本会写入 `mechanism.puzzle_id`；下一夜从已用脚本回读，继续避重。

`generate_batch` 默认仍走旧的“模板 + 布局库”路径，避免改变既有的 57 条预生成池；需要批量铺题库时再显式打开后续开关。

## 8. 从 10 到 100：内容排期

目标分布（写死在 `target_size=100`，随内容追加不改变）：

| 档位 | 当前 | 目标 | 到目标还差 |
| ---: | ---: | ---: | ---: |
| 1 | 2 | 17 | 15 |
| 2 | 2 | 17 | 15 |
| 3 | 2 | 17 | 15 |
| 4 | 2 | 17 | 15 |
| 5 | 1 | 16 | 15 |
| 6 | 1 | 16 | 15 |
| **合计** | **10** | **100** | **90** |

建议的机关类型总配额：镜阵 25、拉闸 25、符号锁 25、刻度盘 25。每条题至少适配 2 个房间；每个房间在每个档位至少 3 道可用题，保证 `slot_count=2` 时有余量。

后续批次建议顺序：

1. **先补 5/6 档**（各 15 道）：目前玩家到 5/6 档时大部分房间只能拿到 1 道题，这是最先暴露的缺口；
2. **补 1–4 档各 15 道**，每档按“镜阵 4、拉闸 4、符号锁 4、刻度盘 3”铺；
3. **引入 1 种新机关类型**之前先看题库是否还会重复：如果 100 道题里同一交互已经因为答案空间变大而显得换皮，再按研究文档 §4.3 增加“约束网格/演绎板”等新家族，而不是继续加同一类锁；
4. 每批追加后必须跑：
   - `pytest tests/test_puzzle_bank.py`；
   - `python -m app.cli puzzle-bank`（0 errors）；
   - 对镜阵新题单独确认唯一解。

## 9. 质量门槛（每道新题都要过）

- 明确目标：玩家不读策划注释也知道要做什么；
- 线索可达：答案所需的信息都在题面/图例/刻痕里；
- 至少有 1 次变换：除 1 档外，线索不能直接是答案；
- 诱饵成立：错误假设能满足大部分条件，只在一个条件上失败；
- 反馈可学习：`failure_modes` 至少 2 种，错误提示不要只说“错了”；
- 提示分层：L1 方向、L2 关系、L3 一步；
- 唯一解：镜阵用求解器；其余机关由参数约束保证；
- 不泄题：`hint_ladder` 前两层和 `clue` 不包含完整答案；
- 场景整合：题目在 `rooms` 里成立，解开的奖励能接进房间道具链。
