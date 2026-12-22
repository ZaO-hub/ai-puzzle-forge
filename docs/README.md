# 文档索引

| # | 文档 | 一句话 | 适合谁看 |
| --- | --- | --- | --- |
| 01 | [方案总览](01-方案总览.md) | 要解决什么、能力如何对应需求、为什么选 Unity+DeepSeek+MongoDB | 所有人、决策者 |
| 02 | [系统架构](02-系统架构.md) | 分层、组件职责、关键流程时序、8 条 ADR、降级矩阵 | 后端、架构师 |
| 03 | [数据模型](03-数据模型.md) | 9 个集合的字段与索引、聚合管道、数据生命周期、并发 | 后端、DBA |
| 04 | [API 文档](04-API接口文档.md) | 鉴权与 scope、20 个接口、错误码、curl 示例 | 客户端、第三方 |
| 05 | [AI 与提示词](05-AI能力与提示词工程.md) | Prompt 契约、质量闸门、成本模型、评测与 A/B | 算法、策划 |
| 06 | [难度算法](06-难度自适应算法.md) | Elo 公式、目标成功率、校准、仿真数据与局限 | 算法、策划 |
| 07 | [部署运维](07-部署与运维.md) | 三种部署方式、环境变量、监控告警、Runbook | 运维、SRE |
| 08 | [项目计划](08-项目计划与验收.md) | 里程碑、WBS、验收标准、风险、KPI | 项目经理 |
| 09 | [客户端接入](09-Unity客户端与前端接入.md) | Unity 分层、状态机、交互细节、埋点字典 | Unity、UX |
| 10 | [游戏策划案·雾港灯塔](10-游戏策划案-雾港灯塔.md) | 单一主题、可点击场景与机关、AI 生成关卡剧本 | 所有人、策划 |
| 11 | [扩展策划案·无尽守夜](11-无尽守夜策划案.md) | Roguelike 无限天数、5 天周期、4 结局、难度自适应、Token 估算 | 所有人、策划、后端 |
| WP | [工作包索引](work-packages/README.md) | 6 个可独立分派的工作包：M1 场景引擎 / M2 周目循环 / M3 后端 / M4 AI 生成 / M5 内容 / M6 实时沙盒 | 各工作区、承包方 |
| WP-0 | [共享契约](work-packages/00-shared-contracts.md) | SceneScript v1、Run API、事件字典、评分/结局规则、TemplateSpec | 所有开发工作区 |
| WP-H | [M1 → M2 交接](work-packages/M1-to-M2-handoff.md) | SceneScript 运行时接口、事件→埋点映射、metrics 口径与 M2 接入示例 | M2、集成方 |
| WP-M3 | [M3 后端实现报告](work-packages/M3-backend-report.md) | Run API、评分/自适应/结局、night_scripts 导入与 curl 联调示例 | 后端、客户端、集成方 |
| WP-M45 | [M4+M5 内容包与生成链路](work-packages/M4-M5-content-report.md) | 6 个 TemplateSpec、故事圣经/结局/碎片/难度/试玩方案、M4 模板填槽与校验 | 内容、后端、AI 工程 |
| WP-M6 | [M6 实时生成沙盒](work-packages/M6-sandbox-report.md) | 隔离沙盒接口、预算/缓存/校验、评测脚本与 DeepSeek 实机结果 | AI 工程、后端、评审 |
| R1 | [解谜设计研究：从找东西—开锁到推理—验证](research/2026-12-22-puzzle-design-research.md) | 锈湖等 8 款解谜的底层结构、驱动、难度曲线，以及本地审计与改造建议 | 所有人、策划、AI 工程 |
| R2 | [谜题重建·第一轮实现报告](reports/puzzle-rebuild-report.md) | `mirror_light` 光路镜阵、派生线索、Night1/灯塔模板重构与验证结果 | 所有人、策划、Unity、AI 工程 |
| R3 | [谜题重建·第二轮：镜阵多布局与 tier 自动选关](reports/puzzle-layout-bank-report.md) | 每 tier 4 套镜阵、`layout_bank` 自动选关、Night1 重开换阵、Mock Run 按 tier 选阵与验证结果 | 所有人、策划、Unity、AI 工程 |
| R4 | [谜题重建·第三轮：镜阵铺量收尾与表现力升级](reports/puzzle-priority-report.md) | 生成池自动铺满、tier 4–6 镜阵、光束线段/镜片动画/目标光晕/错误闪红与验证结果 | 所有人、策划、Unity、AI 工程 |
| R5 | [谜题重建·第四轮：守夜手记与并行线索链](reports/puzzle-notebook-report.md) | `SceneScript.clues`/`add_clue`、手记 UI、`signal_room_v1` 双线索链与示例 | 所有人、策划、Unity、AI 工程 |
| R6 | [谜题重建·第五轮：肉鸽每日不重复与谜题池扩展](reports/puzzle-roguelike-report.md) | 整局脚本去重、58 条 Mock deck、工具间双线索链、6 模板/4 机制轮换 | 所有人、策划、Unity、AI 工程 |
| R7 | [谜题重建·第六轮：真实 API、按天生成与线索闭环](reports/puzzle-api-on-demand-report.md) | Run.unity 默认真实 API、后端按天生成脚本、线索机制关联与校验拒绝重复/无来源线索 | 所有人、策划、Unity、AI 工程 |
| R8 | [谜题重建·第七轮：作弊模式（快速跳过本夜）](reports/puzzle-cheat-mode-report.md) | `RunScene` 的 Cheat Mode 开关、跳过本夜按钮、满指标结算与不扣灯油 | 开发、验收 |
| R8 | [谜题重建·第七轮：机关谜题库与按玩家等级抽题](reports/puzzle-bank-report.md) | 10/100 谜题库、6 档难度、同房间多机关分布、抽题 API 与按需生成接入 | 所有人、策划、Unity、AI 工程 |

## 阅读路径

- **想快速跑起来**：根目录 `README.md` → 05 的「成本模型」→ 04 的「核心接口详解」
- **要评审方案**：01 → 02 → 06 → 08
- **要接手开发**：02 → 03 → 04 → 09
- **要上线**：07 → 08 的验收标准 → 07 的上线检查表

## 约定

- 文档随代码演进，接口以 `/docs`（OpenAPI）为准，文档示例与之保持一致；
- 标注 `🔜` 的是规划项，未在本仓库实现；
- 所有数字（成本、延迟、测试数）均来自本仓库实测或明确标注的估算。
