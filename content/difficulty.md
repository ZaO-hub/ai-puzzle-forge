# 难度档位表与模板参数（M5）

> 数值与共享契约 §4 对齐：周期 1 = tier 1–3；周期 2 = tier 2–4；周期 3 = tier 3–5；
> 第 16 天起 = tier 4–6（雾潮每 5 天约 +1 档，上限 6）。

## 1. Tier 总表

| tier | 机制类型 | 机制数/脚本 | 热点（含干扰项） | 干扰项 tier_params | 预计时长 | 说明 |
| ---: | --- | ---: | --- | ---: | ---: | --- |
| 1 | pickup / use_target / mirror_light | 1 | 8–11 | 0 | 240s | 教学：单链道具 + 1 个光路镜阵 |
| 2 | + switch_sequence | 1 | 10–13 | 1–2 | 280s | 引入顺序机关 |
| 3 | + slider | 1–2 | 12–15 | 2–3 | 320s | 多步道具或第二个机关 |
| 4 | 多机关组合 | 2 | 14–16 | 3–4 | 360s | 符号 + 顺序 / 滑块组合 |
| 5 | 全部机制 | 2–3 | 16–18 | 4–6 | 400s | 长链道具 + 多机关 |
| 6 | 全部机制 + 雾潮 | 3 | 18+ | 6–8 | 440s | 塔顶综合考验 |

> TemplateSpec v1 当前每个模板是**单房间**脚本；房间数/天在 v1 中为 1。多房间组合留待
> TemplateSpec v1.1（需要 M4/M5 双方确认并更新共享契约 §10）。tier 的区分由
> 机制数量、干扰项数量（`tier_params.distractors`）与预计时长共同承担。

## 2. 六个模板的 tier 参数

| 模板 | 房间/背景 | 适配 tier | 适配 cycle | 机关类型 | distractors（tier → 数量） |
| --- | --- | --- | --- | --- | --- |
| `lighthouse_hall_v1` | 灯塔门厅 / `lighthouse_hall` | 1–3 | 1–2 | mirror_light | 1→0, 2→2, 3→3 |
| `tool_room_v1` | 工具间 / `tool_room` | 1–3 | 1–2 | switch_sequence | 1→0, 2→1, 3→2 |
| `tide_room_v1` | 潮汐室 / `tide_room` | 2–4 | 1–3 | slider | 2→1, 3→2, 4→3 |
| `stairwell_v1` | 楼梯间 / `stairwell` | 2–4 | 2–3 | switch_sequence | 2→2, 3→3, 4→4 |
| `power_room_v1` | 配电间 / `power_room` | 3–5 | 2–3 | switch_sequence + symbol_lock | 3→2, 4→3, 5→4 |
| `signal_room_v1` | 塔顶信号室 / `signal_room` | 4–6 | 3–4 | slider + switch_sequence + symbol_lock | 4→3, 5→5, 6→6 |

每个模板的 `tier_params` 还给出该档的 `estimated_seconds`，M4 composer 会写入
`SceneScript.estimated_seconds`，用于 DayScore 的 T 分量。

`lighthouse_hall_v1` 的镜阵使用 `layout_bank`：tier 1/2/3 各有 4 套布局（3/4/5 面镜），
composer 按当前 tier 选组、再按 `numbers.mirror_layout` 轮转；每套布局都要求唯一解。

## 3. 校验容差（M4 validator 使用）

- `meta.room_count` 必须等于 `rooms.length`（当前恒为 1）；
- `meta.hotspot_count` 必须等于实际热点总数（含自动生成的干扰 inspect 热点）；
- `meta.distractor_count` 必须等于实际生成的 `distractor_*` 热点数；
- `meta.step_count` 由模板 `solution_skeleton.length` 写入；BFS 最短步数超过 `step_count` 时给出 warning；
- 机制数、热点数、干扰项数以模板 `tier_params` 为准，允许内容作者在 ±1 内微调（validator 不强制数量，只检查声明值一致）。

## 4. 调参旋钮

- 周期阈值 60、日扣灯油线 50（契约固定，若调整需改契约文档）；
- Elo K=32、初始 S=1200、目标表现 70%（`S-147`）；
- 微问卷修正：easy +1 / ok 0 / hard −1，与行为目标取中；
- 雾潮：第 16 天起 `base_tier + floor((day-15)×0.2)`，上限 6；
- 周期档位范围与每天 ±1 平滑（契约 §4）。

## 5. 谜题库的难度分档

`content/puzzle-bank.json` 把难度 1–6 直接对应玩家当前 `tier`，但判断依据从“机关数量”
改成研究文档 §5.4 的推理形状：

| 档位 | 名称 | 谜题要求 |
| ---: | --- | --- |
| 1 | 入门 | 直接观察、单次交互、最多 1 次简单变换 |
| 2 | 简单 | 1 条线索 + 1 次映射/算术变换，或更大的搜索空间 |
| 3 | 标准 | 多条信息交叉，或需要接受反直觉路径 |
| 4 | 困难 | 2 次变换，或同时保持 3–4 个约束 |
| 5 | 专家 | 先选后排，存在明确干扰项，需要全局排除 |
| 6 | 雾潮 | 长链空间推理，所有元素都必须进入正确关系 |

当前 10 / 100 道，目标分布为每档 17/17/17/17/16/16；抽取时优先精确匹配玩家等级，
只有题量不足时才按最近档位补位，并由 `exact_difficulty` / `shortfall` 明确标记。
详见 [谜题库说明](puzzle-bank.md) 与 [第七轮报告](../docs/reports/puzzle-bank-report.md)。
