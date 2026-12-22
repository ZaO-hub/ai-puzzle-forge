# 谜题重建 · 第七轮：机关谜题库与按玩家等级抽题

| 项 | 值 |
| --- | --- |
| 日期 | 2026-12-23 |
| 上一轮 | [第六轮：真实 API、按天生成与线索闭环](puzzle-api-on-demand-report.md) |
| 目标 | 把谜题从房间模板中拆出来，建一个按难度分档、可抽取、可扩充到 100 道的机关谜题库；先落 10 道 |
| 范围 | `content/puzzle-bank.json`、`server/app/puzzle_bank.py`、`routes/puzzle_bank.py`、`NightgenService`、`RunService`、文档与测试 |
| 明确未改 | 评分改革、Unity 面板类型、既有 6 个房间模板的默认生成路径 |

## 1. 为什么要做谜题库

第六轮结束时，系统仍然有 6 个房间模板、4 种机关，每个房间固定一种机关：

- `lighthouse_hall` 只出镜阵；
- `tool_room` 只出拉闸；
- `tide_room` 只出滑块；
- `power_room` / `signal_room` 是固定多机关组合。

这样有两个后果：

1. 同一个房间重复进入时，玩家面对的是同一道题或同一套布局；
2. “按玩家等级抽题”只能抽模板，而模板的数量远少于谜题数量，长周目必然重复。

本轮把“题目”独立成数据：房间提供主题、热点、奖励和道具链，谜题只提供机关类型、参数、答案、提示和设计合同。

## 2. 题库结构

文件：`content/puzzle-bank.json`（单文件，后续可拆目录）。

- `schema_version = 1`、`bank_id = mist_harbor_core`
- `target_size = 100`，当前 `10`
- `difficulty_scale = [1,2,3,4,5,6]`
- `room_profiles`：6 个房间，带默认 `slot_count`；门厅/潮汐室/楼梯间/配电间/信号室默认 2 题，工具间默认 1 题
- `puzzles[]`：每道题包含 `id/title/mechanism_type/difficulty/estimated_seconds/rooms/params/answer/hint_ladder/design/tags/failure_modes`

`design` 必须写清：

- `catch`：玩家第一反应为什么行不通；
- `assumption`：自然但错误的假设；
- `revelation`：解完后能复用的领悟；
- `decoy`：能满足大部分条件、只在一个条件上失败的诱饵；
- `operators` / `aha_type` / `family`：推理原语；
- `inspiration`：对应研究文档里的哪个优秀案例；
- `difficulty_reason`：为什么放在这个档位。

这直接对应研究文档的两条硬标准：优秀谜题三段式（catch → assumption → revelation）与“难度来自线索变换/约束，不来自多一把锁”。

## 3. 首发的 10 道题

| id | 名称 | 机关 | 档 | 房间数 | 核心 Aha | 案例参照 |
| --- | --- | --- | ---: | ---: | --- | --- |
| `pb_mirror_first_light` | 第一束光 | 镜阵 | 1 | 3 | 从目标倒推最后一面镜 | Monument Valley / Gorogoa |
| `pb_switch_lantern_order` | 点灯顺序 | 拉闸 | 1 | 3 | 灯名 → 符号 → 符号序 | The Witness / Rusty Lake |
| `pb_slider_tide_gauge` | 潮汐刻度 | 刻度盘 | 2 | 3 | 相对端点步数 × 步长 | Golden Idol / Obra Dinn |
| `pb_symbol_bell_code` | 铜钟密码 | 符号锁 | 2 | 3 | 符号编号与盘面顺序相反 | The Witness / Gorogoa |
| `pb_mirror_harbor_beacon` | 港口的回光 | 镜阵 | 3 | 4 | 绕远路才是唯一解 | The Witness / Monument Valley |
| `pb_switch_circuit_chain` | 电流回路 | 拉闸 | 3 | 4 | 金属顺序不是规则，图例才是 | Baba Is You / Rusty Lake |
| `pb_symbol_sextant_code` | 六分仪密码 | 符号锁 | 4 | 4 | 四个编号对应四个符号，反向编号 | Obra Dinn / Golden Idol |
| `pb_slider_deep_current` | 深海流速 | 刻度盘 | 4 | 4 | “格”是步长，不是单位值 | Machinarium / The Witness |
| `pb_switch_storm_route` | 风暴航线 | 拉闸 | 5 | 4 | 五盏灯只扳四次，先排除干扰灯 | Baba Is You / Obra Dinn |
| `pb_mirror_abyss` | 雾潮下的回廊 | 镜阵 | 6 | 4 | 7×7 八镜全必需，长回环后进入目标 | The Witness / Monument Valley |

当前分布：镜阵 3、拉闸 3、符号锁 2、刻度盘 2；1–4 档各 2 道，5/6 档各 1 道。所有镜阵均已通过唯一解校验；所有非镜阵题都由 `clues.build_mechanism_clue` 派生线索，且提示前两层与线索都不含完整答案。

## 4. 按玩家等级抽题

`PuzzleBank.draw`：

1. 过滤 `difficulty == player_level`、`room`、`mechanism_type`；
2. 用 `sha256(seed + ":" + puzzle_id)` 排序，保证同 seed 结果可复现；
3. 先排除 `exclude_ids`（最近用过的题）；
4. 精确难度优先；`diversify=true` 时先每个机关类型取一道，再补同类型；
5. 精确池不够且 `fallback=true` 时，才按最近档位补齐；
6. 如果连未排除的池子也耗尽，允许复用，并返回 `reused_excluded=true`。

返回体明确区分：`exact_difficulty`、`shortfall`、`available_at_level`、`returned`。房间分布接口还会返回 `slot_count`、`mechanism_mix`、`difficulty_mix`。

示例（同一个房间、同一等级）：

```text
GET /v1/puzzle-bank/rooms/lighthouse_hall/distribution?player_level=1
→ 镜阵“第一束光” + 拉闸“点灯顺序”

GET /v1/puzzle-bank/rooms/lighthouse_hall/distribution?player_level=4
→ 符号锁“六分仪密码” + 刻度盘“深海流速”
```

## 5. API 与命令行

新增接口（均需 `puzzle:read`）：

| 方法 | 路径 | 说明 |
| --- | --- | --- |
| GET | `/v1/puzzle-bank` | 题库列表与摘要，可按 `player_level/tier`、`room`、`mechanism_type`、`tag` 过滤 |
| GET | `/v1/puzzle-bank/draw` | 按玩家等级抽 1–4 道不重复的题；支持 `seed`、`exclude`、`diversify`、`fallback` |
| GET | `/v1/puzzle-bank/rooms/{room}/distribution` | 按房间的默认题位数抽一套分布 |

命令行：

```bash
cd server
python -m app.cli puzzle-bank
python -m app.cli puzzle-bank --level 3 --room lighthouse_hall --count 2 --seed demo
```

## 6. 接入按需生成

`NightgenService.generate_for_run` 已改为优先从题库抽题：

- 每个机关槽用 `room + tier` 抽取，**强制 `fallback=false`**，避免把相邻档位的题混进当前夜；
- 带 `clue_slots.from_mechanism` 的机关，以及 `show_clue=false` 的机关，保持原类型；否则线索卡无法从机关派生，或在面板里没有可读线索；其余槽位可以换成房间支持的其他机关类型；
- 抽中题目的 `title` 会替换机关热点的显示名；
- 模板的奖励、道具链、热点依赖和 BFS 求解不变；
- 生成的机关会写入 `puzzle_id`；`RunService` 从本局已用脚本中回读这些 id，作为下一夜的 `used_puzzle_ids`，继续避重；
- 没有匹配题时，保留模板原来的机关，旧内容不会因为题库缺题而失效。

`generate_batch` 默认不启用题库，仍走原来的模板 + 布局库路径，以保持既有 57 条预生成池和旧测试不变。

已验证：同一房间（`lighthouse_hall`）、同一等级（1），用不同 seed 可分别抽到拉闸或镜阵；工具间的线索卡机关仍固定为拉闸。详见测试。

## 7. 验证结果

```text
cd server
python -m pytest
124 passed
```

本轮新增 `tests/test_puzzle_bank.py`，覆盖：

- 题库 10 道、目标 100、6 个难度档与 4 种机关类型均非空；
- 每道镜阵唯一解，每道题 clue 不泄题；
- 按玩家等级 1–6 抽题总是命中对应难度；
- 相同 seed 可复现、`exclude` 会避重、精确池耗尽时的 fallback/reuse 标记；
- 同房间不同档位、不同 seed 得到不同机关组合；
- 坏答案、越界难度、重复 id、重复题面、提示泄题、缺少设计合同都会被拒绝；
- 三个 HTTP 接口、错误参数（缺等级、未知房间、越界等级）；
- `generate_for_run` 确实使用题库中的 `puzzle_id`，且线索卡派生的题仍通过场景校验。

## 8. 当前边界

1. 题库目前是 **10 / 100**；`target_size=100` 是目标，剩余 90 道尚未编写。
2. 首发 10 道只使用现有 4 种机关；没有新增 Unity 面板类型。研究文档里的“约束网格/演绎板”等新家族仍未接入运行时。
3. 同房间跨机关混排只对“不带线索卡且 `show_clue` 未关闭的机关槽位”开放；带线索卡的槽位保持原类型。这是为了避免 `from_mechanism` 线索卡失去派生来源。
4. `generate_batch` 默认仍不读题库；只有按需生成（Run API）启用了题库。这样不会改变既有的 57 条预生成池。
5. 5/6 档目前各只有 1 道题，门厅等房间抽 2 题时会出现 `shortfall=1`；这是内容量不足，算法已经显式标记。
6. Unity C# 侧没有改动，也没有新增 `puzzle_id` 字段的强类型模型；`JsonUtility` 会忽略未知字段，现有 C# 校验器不检查未知字段。真实联调时仍应重新跑一次 `NightScriptValidationMenu`。

## 9. 下一步

1. **先补 5/6 档各 15 道**，再补 1–4 档各 15 道，达到 100 道目标；
2. 每档按“镜阵 4、拉闸 4、符号锁 4、刻度盘 3”铺，保证每个房间每档至少 3 道可用题；
3. 补完 100 道后，再评估是否值得新增第 5 种机关（优先考虑研究文档里的“约束网格/演绎板”，而不是继续加同一类锁）；
4. 如果要将 `generate_batch` 也切到题库，打开 `use_puzzle_bank` 并重新生成 Unity Mock 资源与回归；
5. 在真实 API 联调中检查 5/6 档的抽题不足提示，并按 `shortfall` 数据安排下一批内容。
