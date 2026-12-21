# 工作包 M4 · AI 生成链路（模板 + AI 填槽 + 校验）

| 项 | 值 |
| --- | --- |
| 编号 | M4 |
| 角色 | 后端 / AI 内容工程 |
| 依赖 | `00-shared-contracts.md`（SceneScript v1、事件、LLM 网关约定）；M5 的 TemplateSpec 与故事圣经；M3 的 `night_scripts` 集合 |
| 下游 | M3（脚本选择与下发）、M6（可复用校验器） |
| 预估 | 2–3 人日 / 约 150–250k 开发 token |

---

## 1. 目标

建立**可控、可校验、可缓存**的夜间脚本生产线：

```
TemplateSpec（M5） ──► 变量槽位 ──► DeepSeek 填槽（只输出 fills） ──► 校验 ──► 合成 SceneScript ──► 求解器 BFS 校验 ──► night_scripts 入库
```

- 结构（房间、热点、解法骨架、effect 链）由**模板固定**，AI 只填变量与文本；
- 生成失败/校验失败时回退到模板默认值或重试，不允许把坏脚本写入库；
- 支持批量预生成与缓存；实时生成只是兜底；
- 生成叙事碎片并与故事圣经一致性校验。

**不在范围**：Run/评分/下发（M3）、客户端（M1/M2）、实时沙盒评估（M6）、模板与文案设计本身（M5）。

---

## 2. 输入与输出

- **输入**：`content/templates/*.json`（TemplateSpec v1，见 M5 文档）、`content/story-bible.md` + 事实清单（F01…）、`content/endings.json`、`content/fragments.json`（槽位与排期）。
- **输出**：
  - `night_scripts` 文档（SceneScript v1 + `source/source_model/prompt_version/validation` 元数据）；
  - `narrative_fragments` 文档；
  - 生成报告（通过率、失败原因、token/成本）。

---

## 3. 关键设计：只让 AI 填槽，不让 AI 造结构

`fills` 示例（AI 的**唯一**输出，JSON object）：

```json
{
  "items": {"tool": "撬棍", "tool_alt": "铁钩", "distractor_1": "空玻璃瓶"},
  "symbols": {"order": ["△", "○", "□"], "mapping": {"○": 3, "△": 2, "□": 7, "◇": 5}},
  "numbers": {"code": 3},
  "texts": {"intro": "雾港。十月。……", "clue_1": "……", "clue_2": "……", "hint_1": "……", "hint_2": "……", "hint_3": "……", "fragment": "……"}
}
```

- 模板定义每个 slot 的类型/取值域/数量/是否唯一；composer 按 slot 把 fills 写进 SceneScript 的对应位置（热点 label、机制 params/answer、clue/hint 文本、物品名称等）。
- **AI 不产出** effect 链、`kind`、依赖关系、`goals`——这些全部来自模板的 `solution_skeleton`。
- 好处：可解性由结构保证；校验成本低；LLM 失败时可直接回退模板默认 fills。

---

## 4. 详细工作项

### T1 · TemplateSpec 加载与校验

- 读取 `content/templates/*.json`；校验模板自身：slot 引用存在、item_role 有 choices、solution_skeleton 可形成 effect 链、变量域非空。
- 新建 `app/nightgen/templates.py`（加载器 + 数据类）。
- 验收：M5 提供的 6 个模板全部通过自身校验；错误模板有明确报错。

### T2 · Prompt 与填槽

- `app/nightgen/prompts.py`：
  - system：角色/输出契约（仅 `fills` JSON）、语言、**禁止出现答案在 intro 与 hint1-2**、难度风格、安全规则；
  - user：模板 slot 说明 + 取值域 + 故事事实（facts_refs 对应的 Fxx）+ 前一日摘要/避免重复清单 + few-shot 示例；
  - 输出长度控制、温度建议 0.7–0.9、`response_format=json_object`。
- 复用 `app/llm.py` 的 `complete_json`（purpose `nightgen.fills`），记录 token/成本；重试 ≤2，失败回退模板默认 fills。
- 验收：用固定 mock LLM 输出跑通；真实 DeepSeek 调用生成 1 个达标 fills。

### T3 · 校验器（Validator）

新建 `app/nightgen/validate.py`，校验顺序：

1. **fills schema / 取值域**：必填 slot、类型、数量、唯一性、颜色格式、符号在 `symbols` 域内；
2. **composer 后 SceneScript 结构校验**：引用完整（item/flag/mechanism/room）、rect 范围 0..1、`effect` 合法、`goals` 非空；
3. **求解器 BFS**：状态 = (flags, inventory)；动作 = 可见热点 effect + 机制（用 answer 视为可解）；必须可达 `goals`；且必需机制不被死锁（如答案依赖不可得物品 → 已在 effect 图里，BFS 会失败）；
4. **泄题检查**：`intro`、`clues`、`hints[0..1]` 不得含答案字符串（长度 ≥2 时严格；1 字符数字答案检查其出现需在 clues 中允许——按模板约定）；
5. **难度一致性**：`meta.step_count`、房间数、热点数、干扰项数与 tier 表一致（允许容差见 M5 表）；
6. **叙事一致性**（仅碎片）：事实冲突检测（见 T5）。
- 输出：`{ok, errors[], warnings[], stats}`；错误 → 重试；仍失败 → 默认 fills 或下架。
- 验收：构造 10 类坏数据（缺 slot、参考答案不存在、flag 引用错、无解、泄题…），全部被拦截并给出可读原因；`night1` 类脚本通过。

### T4 · Composer（模板 + fills → SceneScript）

- `app/nightgen/compose.py`：按模板的 `hotspots/mechanisms/solution_skeleton/variables` 与 `fills` 生成完整 SceneScript v1（含 answers、narrative）。
- 记录 `prompt_version`、`source=llm`、`model`、`fills_hash`（用于去重/缓存）。
- 验收：同一模板 + 不同 tier 产生合理脚本；`schema_version=1`；能直接导入 M3 的 `night_scripts`。

### T5 · 叙事碎片

- 槽位：`content/fragments.json` 定义 `{slot, cycle, day, facts_refs, text_slot}`；AI 只写 `text`。
- 约束：必须引用至少 1 个事实；禁止与事实清单矛盾（否定词/死亡/身份等检查）；长度限制；不在碎片里泄露未解锁机制答案。
- `app/nightgen/narrative.py`：生成 + 冲突检测 + 入库 `narrative_fragments`；支持批量预生成。
- 验收：4 结局相关的关键事实不被提前泄露；冲突样例被拦截。

### T6 · 预生成与调度

- CLI：`python -m app.cli generate-night-scripts --template lighthouse_hall_v1 --tier 1 --cycle 1 --count 5`
- 生成策略：按（模板 × tier × cycle）各生成 N 变体，去重（fills_hash + 标题），入库 `status=active`；`quarantined` 可人工下架。
- 成本控制：每批设 token 上限；记录 `llm_calls.purpose=nightgen.*`；生成报告落 `docs/reports/nightgen-report.md`。
- 验收：一条命令生成 ≥5 个通过校验的脚本；重复执行不产生完全重复项（除非允许）。

### T7 · 测试

- 离线：golden template + 确定性 fills → composer + validator；mock LLM 成功/失败/非法 JSON → 重试/回退；
- 叙事：事实冲突样例；泄题样例；
- 可选：`@pytest.mark.live` 真实 DeepSeek 冒烟（默认跳过）。
- 验收：`pytest -q` 全绿；生成指标可查询。

---

## 5. 交付物清单

| 文件 | 说明 |
| --- | --- |
| `app/nightgen/templates.py` | 模板加载/自检 |
| `app/nightgen/prompts.py` | 填槽/叙事 prompt |
| `app/nightgen/compose.py` | TemplateSpec + fills → SceneScript |
| `app/nightgen/validate.py` | 校验器（schema/结构/BFS/泄题/难度/叙事） |
| `app/nightgen/narrative.py` | 碎片生成 + 冲突检测 |
| `app/cli.py`（修改） | 生成命令、报告 |
| `content/` 读取约定、测试 fixtures | 模板/事实/样例 |
| 文档：`docs/05-...` 增补“填槽生成”章节（可选） | — |

---

## 6. Definition of Done

- [x] 6 个模板 × tier 可填槽生成并全部通过校验（批量 ≥ 30 条）
- [x] 校验器覆盖 6 类错误并给出可读信息；无坏脚本入库
- [x] 失败回退可用；重复生成有去重/缓存键
- [x] 叙事碎片按槽位生成、与事实清单无冲突；关键事实按天解锁
- [x] LLM 调用与成本记录到 `llm_calls`；生成报告可复现
- [x] 测试全绿；提交说明引用 M4

> 实现与验证记录见 [`M4-M5-content-report.md`](M4-M5-content-report.md)。
> 真实 DeepSeek/OpenAI live 调用需在配置密钥后执行；无密钥环境使用 mock LLM/离线回退测试。

---

## 7. 风险与注意事项

| 风险 | 对策 |
| --- | --- |
| 模型不遵守 JSON/字段 | `response_format=json_object` + Pydantic 解析 + 重试 + 回退默认 fills |
| 答案被写进故事/提示 | 校验器泄题检测；提示分三级；intro/hint1-2 严格 |
| 模板自身有死锁 | 模板自检 + BFS；模板评审（M5） |
| 叙事矛盾 | 事实清单 + 冲突检测 + 人工抽检；关键事实槽位冻结 |
| token 成本失控 | 预生成 + 缓存 + 批量 token 上限 + `llm_calls` 审计 |
| 生成内容重复 | fills_hash 去重；同模板变量域组合枚举；人工下架 |
