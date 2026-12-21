# 工作包 M5 · 内容与数值（策划 / 内容生产）

| 项 | 值 |
| --- | --- |
| 编号 | M5 |
| 角色 | 策划 / 内容设计 |
| 依赖 | 无（可与 M1 并行启动）；与 M4 共同确认 `TemplateSpec v1` |
| 下游 | M4（按模板填槽）、M2（渲染文案/结局）、M3（结局/碎片入库） |
| 预估 | 2–3 人日 |

---

## 1. 目标

交付一套**可直接被程序消费的内容包**：

1. 6 个房间模板（TemplateSpec v1，含热点槽位、机关槽位、解法骨架、变量域、tier 参数）；
2. 故事圣经 + 事实清单（F01…）+ 碎片排期表；
3. 4 个结局的最终文案；
4. 难度档位表与调参方案；
5. 试玩与验收脚本（问卷、指标）。

**不在范围**：写代码/写生成器（M4）、实现渲染（M1）、实现结算（M3）。

---

## 2. 交付物（建议路径）

```
content/
├── templates/
│   ├── lighthouse_hall_v1.json     # 灯塔门厅（周期 1 主打）
│   ├── tool_room_v1.json           # 工具间
│   ├── tide_room_v1.json           # 潮汐室
│   ├── stairwell_v1.json           # 楼梯间
│   ├── power_room_v1.json          # 配电间
│   └── signal_room_v1.json         # 塔顶信号室
├── story-bible.md                  # 世界观/人物/事实清单/时间线/禁忌
├── fragments.json                  # 碎片槽位与排期（day → slot → facts）
├── endings.json                    # end_1..end_4 标题与正文
├── difficulty.md                   # 难度档位表 + 参数标定
├── mechanism-library.md            # 机关行为/提示/难度说明
└── playtest-plan.md                # 试玩脚本、问卷、指标、通过线
```

---

## 3. TemplateSpec v1（与 M4 共同确认的输入格式）

> 该格式是 M4 composer 的输入；字段以 M4 实际读取为准，开工前双方对齐并写回 `00-shared-contracts.md` §10。

```json
{
  "schema_version": 1,
  "template_id": "lighthouse_hall_v1",
  "display_name": "灯塔门厅",
  "room": {"id": "hall", "name": "灯塔门厅", "background": "lighthouse_hall"},
  "tier_range": [1, 3],
  "cycle_range": [1, 3],
  "item_roles": [
    {"role": "tool", "label_choices": ["撬棍", "铁钩", "扳手"], "glyph_choices": ["撬", "钩", "扳"], "description": "..."},
    {"role": "tool2", "label_choices": ["螺丝刀", "小刀"], "glyph_choices": ["刀"], "description": "..."},
    {"role": "wick", "label_choices": ["灯芯", "棉芯"], "glyph_choices": ["芯"], "description": "..."},
    {"role": "note", "label_choices": ["符号便条"], "glyph_choices": ["条"], "description": "..."},
    {"role": "fuel", "label_choices": ["煤油", "灯油"], "glyph_choices": ["油"], "description": "..."},
    {"role": "lamp", "label_choices": ["提灯"], "glyph_choices": ["灯"], "description": "..."}
  ],
  "variable_slots": {
    "symbols.set": ["○", "△", "□", "◇"],
    "symbols.order": {"length": 3, "unique": true, "subset_of": "symbols.set"},
    "symbols.mapping": {"map_to": [1, 2, 3, 4, 5, 6, 7], "injective": true},
    "texts.clue_1": {"max_len": 40},
    "texts.clue_2": {"max_len": 40},
    "texts.hint_1": {"max_len": 40},
    "texts.hint_2": {"max_len": 40},
    "texts.hint_3": {"max_len": 40}
  },
  "hotspot_slots": [
    {"slot": "tool_pickup", "kind": "pickup", "item": "tool", "rect": [0.14, 0.70, 0.06, 0.20],
     "visual": {"shape": "rect", "color": "#8A97A6", "rotation": 18}, "role": "tool"},
    {"slot": "toolbox", "kind": "use_target", "rect": [0.75, 0.66, 0.12, 0.13], "role": "use_tool",
     "accepts": ["tool"], "gives": ["tool2", "matches"], "flag": "toolbox_open", "role_text": "..."},
    {"slot": "tide_map", "kind": "use_target", "rect": [0.60, 0.42, 0.12, 0.16], "accepts": ["tool2"],
     "gives": ["wick", "note"], "flag": "map_removed"},
    {"slot": "drawer", "kind": "mechanism", "mechanism": "lock", "rect": [0.70, 0.50, 0.14, 0.14]},
    {"slot": "lamp", "kind": "use_target", "rect": [0.48, 0.52, 0.14, 0.20], "role": "lamp_use",
     "requires": [], "rules_ref": "lamp_sequence"},
    {"slot": "signal_stand", "kind": "use_target", "rect": [0.10, 0.55, 0.10, 0.22], "accepts": ["lamp"], "goal": "lantern_placed"}
  ],
  "mechanism_slots": [
    {"slot": "lock", "type": "symbol_lock", "params": {"slots": 3, "symbols_ref": "symbols.set"},
     "answer_ref": "symbols.order", "reward": {"flags": ["drawer_open"], "items": ["fuel"], "message_ref": "texts.lock_ok"},
     "reject_message_ref": "texts.lock_bad"}
  ],
  "item_graph": {
    "tool": {"source": "pickup", "target": "toolbox"},
    "tool2": {"source": "toolbox", "target": "tide_map"},
    "wick": {"source": "tide_map", "target": "lamp"},
    "note": {"source": "tide_map", "target": "lock"},
    "fuel": {"source": "lock", "target": "lamp"},
    "lamp": {"source": "lamp", "target": "signal_stand"}
  },
  "solution_skeleton": ["lock_click", "tool_pickup", "toolbox", "tide_map", "drawer", "lamp:wick", "lamp:fuel", "lamp:ignite", "signal_stand"],
  "narrative_slots": {"intro": "text", "outro": "text", "memory_slot": "night_1", "hint_count": 3},
  "distractor_pool": ["空玻璃瓶", "旧渔网", "断弦的吉他"],
  "tier_params": {"1": {"extra_hotspots": 0, "distractors": 0}, "2": {"extra_hotspots": 1, "distractors": 2}, "3": {"extra_hotspots": 2, "distractors": 3}}
}
```

> 说明：示例仅示意；M4 会以"槽位 → fills"映射实现 composer。`lamp_sequence` 的三步（灯芯→煤油→点火）建议直接展开为 3 个 `use_target` 规则槽位，避免条件分支。

---

## 4. 六个房间模板（设计与难度）

| 模板 | 房间 | 核心机关（P1） | 适配 tier | 适配周期 | 解法骨架（示例） |
| --- | --- | --- | --- | --- | --- |
| `lighthouse_hall_v1` | 灯塔门厅 | 拾取 + 使用道具 + 符号锁 | 1–3 | 1–2 | 撬棍→工具箱→螺丝刀→潮汐图→灯芯/便条→符号锁→煤油→灯→提灯→信号台 |
| `tool_room_v1` | 工具间 | 拾取 + use_target + 拉闸顺序 | 1–3 | 1–2 | 找保险丝→修配电→拉闸→取钥匙 |
| `tide_room_v1` | 潮汐室 | 滑块（刻度）+ 观察 | 2–4 | 1–3 | 读潮汐表→对齐刻度→开暗格取油 |
| `stairwell_v1` | 楼梯间 | 拉闸顺序 + 光影 | 2–4 | 2–3 | 点亮壁灯→发现刻痕→按序拉闸→上楼 |
| `power_room_v1` | 配电间 | 拉闸 + 接线 use_target + 符号锁 | 3–5 | 2–3 | 工具箱→接线→合闸→抽屉密码 |
| `signal_room_v1` | 塔顶信号室 | 综合（符号/滑块/顺序） | 4–6 | 3 / 16+ | 修复信号灯→校准频率→点亮塔顶 |

每个模板需要产出：热点槽位布局（归一化 rect）、视觉描述（形状/颜色/旋转/占位字形）、道具图、解法骨架、变量域、tier 参数、叙事槽位、引用事实。

---

## 5. 故事圣经与事实清单（摘要，M5 负责定稿）

**基调**：克制的微悬疑、带一点温情；不吓人、不血腥。

### 事实清单（不可被 AI 改写/矛盾）
- **F01** 雾港：孤岛渔村，约 40 户，出村靠渡船，秋冬多雾。
- **F02** 灯塔：礁石上，每夜必须点亮；灯灭之夜，海上会传来"回声"（像人声，不是怪物）。
- **F03** 老秦：上一任守夜人，守夜 29 年，7 天前失踪；留下半本日志、录音带、合影、塔里的刻痕。
- **F04** 灯塔结构：底层门厅与工具间；地下潮汐室与配电间；中段楼梯间；塔顶信号室；灯室。
- **F05** 点灯条件：灯芯 + 煤油 + 火；灯油每晚消耗；灯油不足则灯灭。
- **F06** 回声：不是语言，是"下一位守夜人"的声音；老秦听懂了；他尝试过离开。
- **F07** 守夜规则：灯不能灭；守夜人不能离岛过夜；每任守夜人至少守满"三个五天"。
- **F08** 真相：十五夜后雾潮上涨；老秦最终把自己留在灯里（成为灯的一部分），让灯继续亮。
- **F09** 玩家：接替者；时间线从老秦失踪第 7 天、第一夜开始。
- **F10** 真结局：灯油耗尽时，玩家看见老秦在船上把灯递给自己，自己成为下一任。

### 揭示排期（day → 事实/碎片）

| 天 | 解锁事实 | 碎片槽位（示例） |
| --- | --- | --- |
| 1 | F01, F04 | `frag_night_1`（日志：灯不能灭） |
| 2 | F02 | `frag_night_2`（刻痕：别数回声） |
| 3 | F03 | `frag_night_3`（日志：老秦失踪） |
| 4 | F05 | `frag_night_4`（便条：灯芯煤油火） |
| 5 | F04, F07 | `frag_night_5`（周期总结旁白） |
| 6–10 | F06, F07 推进 | `frag_night_6` … `frag_night_10`（录音带 1–5） |
| 11–15 | F08, F09 逐步 | `frag_night_11` … `frag_night_15`（照片/刻痕/最后一页日志） |
| 16+ | F10（真结局条件） | 不新增事实；变体重放/回响 |

- **禁忌**（AI 不得写）：老秦还活着；玩家是老秦的亲属；回声是怪物/鬼；存在第二个守夜人组织；出现现实品牌/真实人物。
- 碎片规则：每条碎片必须 `facts_refs` 至少 1 个事实；不得提前解锁未到期事实；单条 30–120 字。

---

## 6. 四个结局（最终文案方向；M5 定稿）

- **end_1 ·《灯灭》**：你没撑过第一个五天。雾从门缝里流进来，灯芯最后闪了一下，像有人在很远的地方喊你的名字。第二天，村里人把钥匙收了回去。
- **end_2 ·《回声》**：你守过了第一个五天，却没能守过第二个。录音带自己转了起来，老秦的声音说"别让灯灭"。你终于明白，他当年不是求救，而是在告诉你真相的一半。
- **end_3 ·《雾潮》**：你离塔顶只差一步。雾漫上楼梯，灯油在手里见了底。回声第一次清楚地叫出了你的名字——那是下一任守夜人的声音。
- **end_4 ·《长明》**（真结局）：十五夜之后，灯油耗尽的那晚，你把找回的记忆碎片摆在一起，终于读懂老秦最后一页日志。雾散开，海面浮起一艘船，船头站着老秦。他什么也没说，只是把灯递给你。你接过来，转身往塔顶走。

---

## 7. 难度档位表

| 档 | 房间/天 | 谜题链/天 | 关键步数 | 热点 | 干扰项 | 交互类型 |
| --- | --- | --- | --- | --- | --- | --- |
| 1 | 1 | 1 | 4 | 8 | 0–1 | pickup / use / symbol_lock |
| 2 | 1 | 1–2 | 5 | 10 | 2 | + switch_sequence |
| 3 | 2 | 2 | 6 | 12 | 3 | + slider |
| 4 | 2 | 2–3 | 7 | 14 | 4 | 多道具组合 |
| 5 | 3 | 3 | 8–10 | 16 | 5–6 | 全部 |
| 6 | 3 | 3–4 | 10+ | 18 | 6–8 | 全部 + 雾潮 |

`difficulty.md` 需给出每档在每个模板下的具体 `tier_params`（额外热点数、干扰项数、是否多房间）与生成容差（校验器使用）。

---

## 8. 试玩与调参方案（`playtest-plan.md`）

- 试玩人数：≥ 5；每人至少 1 个完整 15 天周目（可用调试开关加速）；记录：
  - 第一周期通过率（目标 50–70%）、15 天完成率（≥30%）、平均每夜时长（5–8 分钟）；
  - 提示使用率、放弃率、调查完成度、问卷分布；
  - 主观评分（1–5）：有趣、清楚、太难/太简单、想继续玩；
- 调参项：周期阈值 60、日扣灯油线 50、ElO K=32、目标成功率 0.70、雾潮 0.2/天、问卷合成权重；
- 通过线：见 `docs/11-无尽守夜策划案.md` §9.2。

---

## 9. Definition of Done

- [x] 6 个模板 JSON 通过 M4 的模板自检（无死锁、槽位齐全）
- [x] 每个模板至少 1 个"手工 fills"可合成可解脚本
- [x] 故事圣经定稿：事实清单、禁忌、揭示排期、碎片槽位（15 天）齐全
- [x] 4 个结局定稿（`endings.json`）且与事实清单一致
- [x] 难度表 + 每模板 tier 参数 + 容差写入 `difficulty.md`
- [x] 试玩方案/问卷/指标齐全，可直接执行
- [x] 提交说明引用 M5

> 内容包位置：`content/`；实现与验证记录见 [`M4-M5-content-report.md`](M4-M5-content-report.md)。
