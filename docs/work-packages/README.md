# 工作包索引（Work Packages）

本轮扩展拆为 **5 个核心工作包 + 1 个独立沙盒模块**，可分别交给不同工作区并行开发。
每个模块的细节见对应文档；所有模块共享 [`00-shared-contracts.md`](00-shared-contracts.md)。

## 包列表

| 包 | 名称 | 主要产出 | 依赖 | 建议顺序 |
| --- | --- | --- | --- | --- |
| **M1** | [场景引擎通用化（Unity）](M1-scene-engine.md) | 数据驱动 SceneScript 运行时：房间/热点/物品/机关/规则/状态/事件 | 00 契约 | 1（A） |
| **M2** | [周目循环与 UI（Unity）](M2-run-loop-client.md) | RunController、日/周期结算、灯油、4 结局、问卷、埋点采集 | M1 接口、00 契约、M3 接口（可 Mock 并行） | 2（B） |
| **M3** | [后端 Run/评分/自适应](M3-backend-runs.md) | runs/run_days/night_scripts、Run API、评分、难度算法、结局判定、分析 | 00 契约 | 2（可与 M2 并行） |
| **M4** | [AI 生成链路（模板+填槽）](M4-ai-generation-pipeline.md) | 模板→SceneScript 生成、求解器校验、叙事碎片、缓存/预生成 | 00 契约、M5 模板、M1 运行时约定 | 3 |
| **M5** | [内容与数值（策划）](M5-content-balance.md) | 6 个房间模板、机关库、故事圣经、4 结局文案、难度表、试玩方案 | — | 1（与 M1 并行） |
| **M6** | [AI 实时生成沙盒（独立实验）](M6-realtime-sandbox.md) | 沙盒场景 + 低成本实时生成 endpoint + 预算/指标/开关 | M1、M3 LLM 网关、M4 校验器（可选） | 4 |

> M1 已于 2026-12-21 验收，SceneScript 运行时已冻结并移交 M2：
> [M1 → M2 交接文档](M1-to-M2-handoff.md)。
>
> M2 的 Mock 15 天循环验证、覆盖范围与已知边界见
> [M2 · Mock 15 天周目验证报告](M2-mock-15day-report.md)。
>
> M3 的 Run API、评分/自适应/结局实现与联调方式见
> [M3 · 后端实现报告](M3-backend-report.md)。
>
> M4/M5 的内容包、模板填槽生成与校验实现见
> [M4 + M5 · 内容包与生成链路报告](M4-M5-content-report.md)。
>
> M6 的实时生成沙盒、预算/缓存/校验实现与实机评估见
> [M6 · AI 实时生成沙盒报告](M6-sandbox-report.md)。

## 协作约定

- **契约先行**：`00-shared-contracts.md` 定义 SceneScript v1、Run API、事件字典、判定规则与数值公式。任何包要改契约，必须 bump `schema_version` 并通知其他包；不允许私自加字段名。
- **统一技术基线**：Unity 2022.3.6f1 / C# 9；后端 FastAPI + 现有 `Store` 抽象（memory/mongo 双后端）；JSON 字段 `snake_case`；错误统一信封 `{"error":{"code","message","details","request_id"}}`；时间 UTC ISO-8601。
- **并行策略**：M1 与 M3 在契约定稿后即可并行；M2 用 `MockRunApi` 对着契约开发；M4 先用手工模板 + 校验器（不依赖 LLM）跑通，再接 DeepSeek；M6 最后做，且只走隔离命名空间。
- **交付门禁（Definition of Done）**：
  1. Unity：`Unity.exe -batchmode -nographics -quit -projectPath unity` 编译通过；后端：`pytest -q` 全绿；
  2. 本包 DoD 清单逐项勾选；
  3. 新增/变更的契约字段已同步 `00-shared-contracts.md`；
  4. 提交说明引用工作包编号；分支名 `feature/wp-mN-<short>`。
- **本包自包含**：每个模块文档都写明了目标、范围、输入输出、任务分解、验收标准与风险，转发单个文件即可开工；涉及跨包字段时以 `00-shared-contracts.md` 为准（随包转发）。

## 已确认的产品规则（速查）

- 周期 = 5 天；周期评分 = 5 天日评分平均；**≥60 通过**，否则强制结束。
- 灯油（生命值）= 3 格；日评分 <50 或放弃本夜 → −1；灯油 0 → 强制结束。
- 结局 = 死亡时已通过周期数：0→End1，1→End2，2→End3，3→End4（真结局）。
- 第 1–15 天有周期总结；第 16 天起无总结，难度按最后曲线 + “雾潮”缓慢加难，灯油归零进入 End4。
- 难度自适应：隐藏能力值 Elo + 日评分；目标表现 70%；每天最多升降 1 档；微问卷（**非强制、点击式**）修正 ±1 档。
- AI 策略：主线用“人工模板 + AI 填槽 + 求解器校验”；另设 M6 沙盒评估“更自由的实时生成”（最低模型、预算封顶）。
- 场景量：6 个房间模板；难度档 1–6 控制房间数/谜题链数/步骤/热点/干扰项。

## 先做哪两个

按你的确认，过完文档先做 **A = M1（场景引擎通用化）**，再做 **B = M2（周目循环）**。
M1 已验收并把 SceneScript 运行时交给 M2（见[交接文档](M1-to-M2-handoff.md)）；
M2 先用 Mock 数据跑通完整 15 天循环，再接 M3。
