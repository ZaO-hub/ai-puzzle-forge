# 09 · Unity 客户端与前端接入

## 1. 客户端分层

```mermaid
flowchart TB
    subgraph UI
        HUD[PuzzleHUD<br/>文本/按钮/输入]
    end
    subgraph Runtime
        GS[GameSessionController<br/>状态机]
        DD[DifficultyDirector<br/>本地成功率预测]
        OC[OfflineCache<br/>会话缓存 + 待提交]
    end
    subgraph Core
        C[PuzzleForgeClient<br/>HTTP/重试/错误]
        M[DTO 模型]
    end
    subgraph Telemetry
        TB[TelemetryBuffer]
    end
    HUD -->|按钮事件| GS
    GS --> C
    GS --> DD
    GS --> TB --> C
    GS --> OC --> C
    C --> M
```

原则：**UI 不碰网络，网络不碰业务状态，服务端是唯一权威**。

## 2. 场景搭建

| 节点 | 组件 | 说明 |
| --- | --- | --- |
| `PuzzleForgeClient` | `PuzzleForgeClient` + `ApiConfig` | 全局单例，`DontDestroyOnLoad` |
| `TelemetryBuffer` | `TelemetryBuffer` | 引用 client，`playerId` 由控制器注入 |
| `OfflineCache` | `OfflineCache` | 引用 client，每 30s 重放待提交答案 |
| `GameSessionController` | `GameSessionController` | 串起 client / telemetry / hud / offlineCache |
| `Canvas/PuzzleHUD` | `PuzzleHUD` | 绑定 12 个 Text、1 个 InputField、4 个 Button、3 个 Panel |

按钮连接（Inspector → `OnClick`）：

| 按钮 | 目标方法 |
| --- | --- |
| 提交答案 | `GameSessionController.SubmitAnswer` |
| 提示 | `GameSessionController.RequestHint` |
| 跳过 | `GameSessionController.SkipPuzzle` |
| 下一题 | `GameSessionController.Continue` |

## 3. 对局状态机

```mermaid
stateDiagram-v2
    [*] --> 主菜单
    主菜单 --> 加载档案: 连接 + 拉取 profile
    主菜单 --> 闯关中: 开始游戏 / 每日挑战
    闯关中 --> 提示: 点击提示
    提示 --> 闯关中
    闯关中 --> 下一题: 答对且未通关
    闯关中 --> 闯关中: 答错（可重试）
    闯关中 --> 结算: 本局最后一道
    结算 --> 主菜单: 返回主菜单
    结算 --> 闯关中: 再来一局
    主菜单 --> [*]: 退出
```

屏幕由 `GameManager` 统一切换：`MenuPanel`（主菜单）、`GameplayPanel`（闯关 HUD）、
`SummaryPanel`（结算）。`GameSessionController` 只负责「一局内的题目循环」，通过
`SessionCompleted` 事件把结果交给 `GameManager`，再驱动 `SummaryScreen` 展示。

- 主菜单：玩家评分 / 段位 / 连胜 + 主题循环选择 + 「开始游戏」「每日挑战」「退出」；
- 每日挑战调用 `GET /v1/sessions/daily`，当天全服同一组题；
- 结算屏：答对 x/y、总分、评分变化、连胜，支持「再来一局」和「返回主菜单」。

## 4. 交互与体验细节

| 场景 | 设计 | 理由 |
| --- | --- | --- |
| 开局等待 | 显示「正在为你生成谜题…」骨架屏 | 冷启动补题可能 1-3s，避免白屏 |
| 计时 | 从题目展示开始计时，暂停时不计 | 与服务端 `time_spent_seconds` 对齐 |
| 提示按钮 | 使用后保留可点（直到 3 级），显示累计扣分 | 让玩家感知「提示有代价但可控」 |
| 卡关引导 | 预测成功率 < 45% 且耗时 > 50% 预期时，主动提示可以要提示 | 降低放弃率 |
| 答错 | 不显示答案，仅给方向性反馈，输入框保留上次内容 | 鼓励再试，减少重复输入 |
| 答对 | 展示解析 + 评分变化 + 连胜 | 即时正反馈是留存关键 |
| 结算 | 段位、连胜、累计解题数，一个「再来一局」按钮 | 缩短下一局路径 |
| 断网 | 顶部条提示「离线模式」，答案本地排队 | 不让网络问题中断心流 |

## 5. 埋点字典

| 事件 | 触发时机 | payload |
| --- | --- | --- |
| `session_started` | 开局成功 | `{mode, size}` |
| `puzzle_viewed` | 每题展示 | `{difficulty, rating}` |
| `hint_viewed` | 解锁提示 | `{level, penalty}` |
| `answer_submitted` | 提交答案 | `{correct, seconds, hints_used}` |
| `answer_correct` / `answer_wrong` | 判定返回 | `{correct, seconds, hints_used}` |
| `session_completed` | 最后一题完成 | `{rating, streak}` |
| `level_abandoned` | 主动跳过 | `{elapsed, hints}` |
| `recommendation_clicked` | 点击推荐 | `{puzzle_id, score}` |

上报策略：**15 秒或 20 条**触发一次 `POST /v1/events`，失败不重试（等下一轮），
本地队列上限 120 条，`PlayerPrefs` 持久化，杀进程不丢。

## 6. 性能注意事项

| 问题 | 建议 |
| --- | --- |
| 文本频繁拼接产生 GC | HUD 用 `StringBuilder` 复用；题目切换才刷新文本 |
| 每帧刷新计时 | 计时文本每 0.25s 更新一次即可 |
| 大量 Text 造成 DrawCall | 合并 Canvas、使用图集；正式项目换 TextMeshPro |
| `async/await` 在 WebGL | `Task.Delay` 不可用，退避改为协程；`UnityWebRequest` 仍可用 |
| 请求风暴 | 提交/提示按钮进入 `Busy` 后禁用，防止连点 |
| 大 JSON 解析 | 题目列表 5-10 条，JsonUtility 足够；不要在主线程解析 MB 级数据 |
| 内存 | 会话缓存只存当前局，历史不落盘 |

## 7. 发布检查清单

- [ ] `ApiConfig.baseUrl` 改为 HTTPS 生产域名
- [ ] `apiKey` 使用 `unity-client` 角色，且不硬编码在公开仓库（走构建注入）
- [ ] 关闭 `autoStart` 调试开关或改为登录后启动
- [ ] 所有 `Debug.Log` 走统一日志开关，Release 包关闭
- [ ] 网络异常、401、429 均有中文提示
- [ ] 离线模式在真机飞行模式下验证
- [ ] iOS ATS / Android cleartext 配置（生产仅 HTTPS）
- [ ] 埋点在 Release 包中验证一次上报成功

## 8. 后续可扩展

- **章节化**：`mode=story` 增加 `chapter_id`，服务端按章节主题组题；
- **每日挑战**：固定种子 + 全服同一组题，排行榜按得分与耗时；
- **UGC 投稿**：玩家出题 → 自动校验 → 人工审核 → 进入题池；
- **多语言**：`locale` 参数已贯通，Prompt 与谜语库需要分别扩语言包。
