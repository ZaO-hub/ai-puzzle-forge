# Unity 客户端（PuzzleForge）

本目录是可直接拷进 Unity 工程的 C# 客户端，负责渲染谜题、计时、分级提示、
答案提交、埋点上报与离线兜底。**答案永远在服务端校验**，客户端拿不到 `answer` 字段。

## 目录

```
Assets/Scripts/PuzzleForge/
├── Core/
│   ├── ApiConfig.cs           # ScriptableObject：baseUrl / apiKey / 超时 / 重试
│   ├── ApiModels.cs           # 与 OpenAPI 一一对应的 DTO（JsonUtility 可序列化）
│   └── PuzzleForgeClient.cs   # UnityWebRequest + async/await + 重试 + 错误映射
├── Runtime/
│   ├── GameSessionController.cs  # 状态机：连接 → 开局 → 答题 → 结算
│   ├── DifficultyDirector.cs     # 客户端 Elo 预测（与服务端同公式）
│   └── OfflineCache.cs           # 会话缓存 + 待提交答案队列
├── Telemetry/
│   └── TelemetryBuffer.cs     # 批量埋点，断网重发，PlayerPrefs 持久化
└── UI/
    └── PuzzleHUD.cs           # uGUI 渲染层，不含游戏逻辑
```

## 接入步骤

1. **拷贝脚本**：把 `Assets/Scripts/PuzzleForge` 整个目录拖进你的 Unity 工程（Unity 2021.3 LTS 及以上）。
2. **创建配置**：`Assets > Create > PuzzleForge > Api Config`，填写：
   - `Base Url`：本地 `http://127.0.0.1:8077`，线上填你的域名（必须 HTTPS）；
   - `Api Key`：用 `unity-client` 角色的 Key（只含 `puzzle:read / session:write / profile:read / telemetry:write`）；
   - `Player Id`：测试期可用固定字符串，正式环境用账号 ID。
3. **搭建场景**（最简 6 个节点）：
   ```
   PuzzleForgeClient      (PuzzleForgeClient + ApiConfig)
   TelemetryBuffer        (TelemetryBuffer，client 指向上一节点)
   OfflineCache           (OfflineCache，client 同上)
   GameSessionController  (GameSessionController，串起 client / telemetry / hud / offlineCache)
   Canvas/PuzzleHUD       (PuzzleHUD，绑定 Text / InputField / Button)
   ```
4. **绑定按钮**（Inspector `OnClick`）：
   - 提交 → `GameSessionController.SubmitAnswer`
   - 提示 → `GameSessionController.RequestHint`
   - 跳过 → `GameSessionController.SkipPuzzle`
   - 下一题 → `GameSessionController.Continue`
5. **运行**：`autoStart` 勾选后进入 Play 模式即自动连接、拉取玩家档案并开局。

## 与服务端的约定

| 行为 | 接口 | 说明 |
| --- | --- | --- |
| 开局 | `POST /v1/sessions` | 服务端按玩家评分选题，返回 5 道题的公开字段 |
| 提示 | `POST /v1/sessions/{id}/hints` | 三级递进，逐级累计扣分（20%/35%/45%） |
| 交卷 | `POST /v1/sessions/{id}/attempts` | 服务端判分、更新 Elo、返回反馈与下一题 |
| 埋点 | `POST /v1/events` | 客户端 15 秒批量上报一次，失败留在本地 |
| 档案 | `GET /v1/players/{id}/profile` | 评分、段位、连胜、偏好题材 |

## 设计取舍

- **不用 Newtonsoft**：`JsonUtility` 足够解析本项目 DTO，少一个依赖；代价是不支持字典与顶层数组，因此埋点 JSON 由 `StringBuilder` 手工拼装并转义。
- **客户端也实现 Elo**：只用于 UI 预测（例如成功率低于 45% 时主动提示可以要提示），最终判定仍以服务端为准，避免改客户端刷分。
- **离线优先**：会话与待提交答案写入 `PlayerPrefs`；WebGL 下 `Task.Delay` 不可用，重试退避需换成协程（`docs/09` 有说明）。
- **未包含美术资源**：HUD 只做功能演示，正式项目建议换成 TextMeshPro + 动画状态机。

## 注意

本目录代码在无 Unity 环境的机器上编写，已按 Unity 2021.3 / C# 9 语法自查，
但**未在 Unity 编辑器中编译验证**。首次导入若有 API 差异（例如 `UnityWebRequest.result`
需要 2020.2+），请以编辑器报错为准，或把 `PuzzleForgeClient.SendAsync` 的
`request.result` 判断替换为 `!request.isNetworkError && !request.isHttpError`。
