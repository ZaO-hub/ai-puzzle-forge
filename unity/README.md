# Unity 客户端（PuzzleForge）

本目录是可直接拷进 Unity 工程的 C# 客户端，负责渲染谜题、计时、分级提示、
答案提交、埋点上报与离线兜底。**答案永远在服务端校验**，客户端拿不到 `answer` 字段。

## P0 原型：《雾港灯塔》第一夜（推荐先玩这个）

- 打开 **`Assets/Scenes/Night1.unity`**，直接点 Play。
- 单主题、可点击剪影场景、物品栏、符号锁、提示、结局；**不需要后端和 API Key**。
- 全场景与 UI 由 `Assets/Scripts/PuzzleForge/Night/Night1Controller.cs` 在运行时用代码生成
  （占位剪影，零美术资源）；所有文字/颜色/坐标都在这一个文件里，方便快速迭代。
- 想重建场景：菜单 `PuzzleForge > Setup Night 1 Scene`。
- 操作：点场景物件观察/拾取；点物品栏选中道具，再点场景物件使用；再点一次已选中的道具可查看说明。
- 攻略（给测试用）：撬棍 → 撬工具箱 → 螺丝刀 → 拆潮汐图 → 灯芯 + 符号便条(△○□) →
  符号锁开抽屉拿煤油 → 灯：装灯芯、倒煤油、点火 → 提灯 → 放上信号台。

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

1. **用 Unity 2022.3 LTS 打开本目录**（`unity/` 是完整工程，含 `Assets/Scenes/Main.unity` 与 `Assets/PuzzleForge/ApiConfig.asset`，已生成）。
2. **填配置**：选中 `Assets/PuzzleForge/ApiConfig.asset`，在 Inspector 里填：
   - `Base Url`：本地 `http://127.0.0.1:8077`，线上填你的 HTTPS 域名；
   - `Api Key`：用 `unity-client` 角色的 Key（只含 `puzzle:read / session:write / profile:read / telemetry:write`）；
   - `Player Id`：测试期可用固定字符串，正式环境用账号 ID。
3. **打开场景**：`Assets/Scenes/Main.unity`，直接点 Play。
4. **（可选）重新生成场景**：菜单 `PuzzleForge > Setup Demo Scene`，会按代码重建场景与 UI。

> 场景是编辑器脚本 `Assets/Scripts/PuzzleForge/Editor/PuzzleForgeSceneSetup.cs` 生成的；
> 想改布局，改这个脚本再点一次菜单即可，不用手动拖节点。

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

- 目标版本 **Unity 2022.3 LTS**（已在 2022.3.6f1 上编译通过、生成场景）。若用更低版本，
  请把 `PuzzleForgeClient.SendAsync` 里的 `request.result` 判断替换为
  `!request.isNetworkError && !request.isHttpError`（2020.2 以下）。
- `ApiConfig.apiKey` 故意留空：正式 Key 属于机密，不应提交进仓库；运行时在 Inspector 里填。
- `Assets/PuzzleForge/ApiConfig.asset` 与 `Assets/Scenes/Main.unity` 是生成产物，可随时用菜单重建。
- WebGL 下 `Task.Delay` 不可用，重试退避需换成协程（`docs/09` 有说明）。
