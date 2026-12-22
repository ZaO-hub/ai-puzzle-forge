# M4 + M5 · 内容包与夜间脚本生成链路报告

| 项 | 值 |
| --- | --- |
| 日期 | 2026-12-22 |
| 对应工作包 | M4（模板 + AI 填槽 + 校验）、M5（内容与数值） |
| 上游依赖 | `00-shared-contracts.md` §6 / §10、M1 运行时、M3 `night_scripts` |
| 下游 | M3 脚本选择与下发、M2 渲染叙事/结局 |

## 1. M5 内容包

路径：`content/`

| 文件 | 内容 |
| --- | --- |
| `templates/lighthouse_hall_v1.json` | 灯塔门厅：拾取 + 使用道具链 + 光路镜阵（`mirror_light`），tier 1–3，cycle 1–2 |
| `templates/tool_room_v1.json` | 工具间：保险丝 → 配电箱 → 拉闸顺序 → 铁门，tier 1–3，cycle 1–2；工作台接线图与墙角刻痕两条线索卡汇合到拉闸面板 |
| `templates/tide_room_v1.json` | 潮汐室：观察潮汐表 + 滑块刻度 → 暗闸取油 → 潮汐灯，tier 2–4，cycle 1–3 |
| `templates/stairwell_v1.json` | 楼梯间：点壁灯 → 发现刻痕 → 拉闸顺序 → 上楼，tier 2–4，cycle 2–3 |
| `templates/power_room_v1.json` | 配电间：工具箱 → 接线 → 合闸 → 符号锁 → 安全门，tier 3–5，cycle 2–3 |
| `templates/signal_room_v1.json` | 塔顶信号室：透镜 → 频率滑块 → 线路顺序 → 符号盘 → 信号灯，tier 4–6，cycle 3–4；值班守则与日志残页两条线索卡汇合到符号盘 |
| `story-bible.md` | 世界观、人物、F01–F10 事实清单、揭示排期、禁忌、碎片规则、四结局方向 |
| `facts.json` | F01–F10 的机器可读事实、解锁日、关键词（供 M4 叙事生成/校验使用） |
| `fragments.json` | 第 1–15 天碎片槽位、`cycle/day/facts_refs/text_slot`、默认文本与长度限制 |
| `endings.json` | `end_1`《灯灭》/ `end_2`《回声》/ `end_3`《雾潮》/ `end_4`《长明》最终文案 |
| `difficulty.md` | 6 个 tier 的机制数/热点/干扰项/预计时长，6 个模板的 tier 与 cycle 范围，调参旋钮 |
| `mechanism-library.md` | `symbol_lock` / `switch_sequence` / `slider` / `mirror_light` 参数、答案、提示方向与模板约定 |
| `playtest-plan.md` | 试玩人数、脚本、指标、问卷、访谈、调参顺序与通过线 |

6 个模板都通过 M4 模板自检：结构、槽位引用、变量域、道具/机关引用、目标可达（BFS）均无错误。

> 说明：TemplateSpec v1 当前 6 个模板均为**单房间**脚本；多房间组合留待 TemplateSpec v1.1
>（需要 M4/M5 双方确认并更新共享契约 §10）。tier 差异由机制数量、`tier_params.distractors`
> 与 `estimated_seconds` 体现。

## 2. M4 生成链路

### 2.1 流程

```text
content/templates/*.json
        │  TemplateSpec v1
        ▼
templates.py  结构自检 / 变量域 / default_fills
        ▼
prompts.py    只让 LLM 输出 fills JSON（purpose=nightgen.fills）
        ▼
validate.py   fills schema → compose → SceneScript 结构校验 → BFS → 泄题 → 难度一致性
        ▼
compose.py    TemplateSpec + fills → SceneScript v1
        ▼
NightgenService → M3 RunService.import_night_scripts → night_scripts
```

### 2.2 主要模块

| 文件 | 说明 |
| --- | --- |
| `server/app/nightgen/templates.py` | TemplateSpec 加载、结构校验、变量域解析、确定性 `default_fills`、`fills_hash` |
| `server/app/nightgen/prompts.py` | 填槽 prompt（只输出 fills）与叙事碎片 prompt |
| `server/app/nightgen/compose.py` | 将热点槽位/机关槽位/叙事槽位展开为 SceneScript v1；自动生成干扰 inspect 热点；写入 `meta` |
| `server/app/nightgen/validate.py` | fills 校验、SceneScript 结构校验、BFS 可达性、答案泄漏检查、meta 难度一致性 |
| `server/app/nightgen/narrative.py` | 碎片默认文本、长度/事实排期/禁忌/真结局关键词冲突检查 |
| `server/app/nightgen/service.py` | LLM 填槽（失败重试 + 回退 default fills）、批量生成、去重/缓存、碎片生成、M3 入库、报告渲染 |

### 2.3 生成与回退策略

- 结构（热点、effect 链、flag、item 角色、机关类型）全部来自模板；LLM 只能填 `items / symbols / numbers / texts / switches`；
- LLM 输出经 `validate_fills` 校验；最多 2 次尝试，失败回退确定性 `default_fills(variant)`；
- 合成后的脚本再次经过完整校验；失败则回退 default fills 再校验；仍失败则不写入 `night_scripts`；
- 同一模板 + tier + cycle 的 `script_id` 由模板、tier、cycle 与 `fills_hash` 决定；重复生成是更新而不是产生重复文档；
- 批量生成按 `(template_id, tier, cycle)` 组合枚举，`count` 用 variant 轮转生成不同 fills；同批内按 script_id 去重；
- 生成报告的 `llm_calls` 统计 `llm_calls.purpose=nightgen.fills`；M4 的所有 LLM 调用都走现有 `LLMGateway.complete_json`，自动记录 token/成本/延迟；
- 叙事碎片生成使用 `purpose=nightgen.fragment`，写入 `narrative_fragments` 集合（`_id=slot`）。

### 2.4 校验覆盖

`validate.py` 可拦截（测试覆盖）：

1. fills 缺槽位 / 类型错 / 超出取值域 / sequence 重复 / 文本超长；
2. 道具引用不存在（`effect.item_unknown`、`rule.accepts`、`reward.item_unknown`）；
3. flag 引用不存在（`flag.requires.unproducible`）；
4. 目标不可达（`bfs.goals`）与目标无生产者（`goal.unproducible`）；
5. 机关参数/答案不合法（符号不在域、顺序长度错、滑块越界等）；
6. 泄题（`leak.answer`：intro 与前两条 hint 出现答案串）；
7. 难度声明不一致（`meta.room_count / hotspot_count / distractor_count / step_count`）；
8. 叙事碎片：长度、事实引用、提前解锁、禁忌词、真结局关键词提前出现。

### 2.5 CLI

```bash
cd server

# 全量生成（不指定 template/tier/cycle 时遍历 6 模板 × 各自 tier/cycle 组合）
python -m app.cli generate-night-scripts --offline --report ../docs/reports/nightgen-report.md

# 指定组合，生成 5 个变体
python -m app.cli generate-night-scripts \
  --template lighthouse_hall_v1 --tier 2 --cycle 1 --count 5 --offline

# 提交到真实 LLM（使用 .env 的 DeepSeek/OpenAI 配置）
python -m app.cli generate-night-scripts --template tide_room_v1 --tier 2 --cycle 1 --count 3

# 生成第 1–15 天叙事碎片（写入 narrative_fragments）
python -m app.cli generate-fragments --offline
```

生成报告示例：[`docs/reports/nightgen-report.md`](../../docs/reports/nightgen-report.md)。

## 3. 验证结果

新增测试：

- `server/tests/test_nightgen.py`
  - 6 个模板结构 + BFS 自检；
  - 离线生成全部模板 × tier/cycle：**57 条脚本全部通过**（镜阵模板自动按 tier 铺满 4 套布局）；
  - 单模板单 tier 生成 5 个不同变体；
  - 重复生成更新不重复；
  - mock LLM 成功 / 非法 fills 重试回退 / None 回退；
  - 10 类坏脚本/坏 fills 被拦截；
  - 15 天碎片生成、禁忌/提前解锁/关键词泄漏拦截；
  - M4 生成脚本可直接驱动 M3 Run API 并得到 100 分；
  - M5 内容包文件与事实/结局/碎片槽位完整性检查。

运行：

```bash
cd server
python -m pytest -q
```

当前结果：**115 passed**（含镜阵自动铺满、布局分布、手记线索卡、15 天脚本去重、按需生成与线索闭环）。

离线生成报告：`requested 57 / ok 57 / errors 0 / llm_calls 0`（含镜阵 `layout_ids` 分布）。

## 4. 已知限制

- 真实 DeepSeek/OpenAI 调用的 live 生成未在无密钥环境下执行；代码路径与 mock LLM 已测试，且复用了现有 `LLMGateway` 的重试/记录逻辑；
- `narrative_fragments` 已生成/入库并有冲突校验，但 M3 的 Run API 与 M2 UI 尚未把碎片接入每日结算/剧情展示（属于后续集成）；
- 模板当前单房间，多房间组合和 tier 5/6 的 3 房间目标留待 TemplateSpec v1.1；
- 生成脚本目前由 M3 的 `night_scripts` 收集，Unity 端 `Resources/night_scripts` 仍是 M1 样例用于 Mock 模式；接入真实 M3 后由后端下发 M4 生成脚本；
- `endings` 已从 `content/endings.json` 读取并写入 M3 `endings` 集合；`facts.json` 为 M5 额外提供的机器可读事实清单（与 `story-bible.md` 同步）。

## 5. 提交

```text
feat(M4/M5): content pack, template composer, validator and fill-slot generation
```
