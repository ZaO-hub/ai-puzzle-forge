# 谜境工坊 · PuzzleForge

**AI 驱动的智能解谜游戏生成系统** —— Unity + DeepSeek + MongoDB

用大模型（DeepSeek，OpenAI 兼容接口）把谜题设计变成可实时生成的服务，用 Elo 双评分把难度从「策划手感」变成可测量、
可自校准的数值，再用 MongoDB 把每一局对局变成下一批谜题的训练信号。

![Python](https://img.shields.io/badge/python-3.11%2B-blue)
![FastAPI](https://img.shields.io/badge/FastAPI-0.115%2B-009688)
![Unity](https://img.shields.io/badge/Unity-2021.3%20LTS-black)
![License](https://img.shields.io/badge/license-MIT-green)

---

## 它解决什么问题

| 痛点 | 传统做法 | 本系统 |
| --- | --- | --- |
| 内容产能 | 策划 1-2 小时/题，2 周被刷完 | LLM 生成 ≈ ¥0.09/题、< 10 秒；离线生成器兜底 |
| 难度错配 | 固定难度，新手 37%、高手 95% | Elo 选题，目标 70% 成功率，实测 62-78% |
| 数据不回流 | 埋点只进报表 | 每次答题更新玩家与谜题评分，直接驱动选题与生成 |

## 核心能力

- **动态生成关卡**：8 种题型 × 6 个主题 × 1-100 难度，JSON Schema 强校验，泄题/重复自动拦截
- **图文机关谜题**：参考锈湖式密室解谜，自带 ASCII/Unicode 场景示意图（`diagram`），优先图案/观察/道具组合类题型
- **机关谜题库**：`content/puzzle-bank.json` 当前 10 道（目标 100 道），按 6 档难度与玩家等级抽取；同一个房间可抽到不同机关组合
- **难度自适应**：Elo 双评分，玩家与谜题互相校准，提示使用会降低胜率权重
- **三级智能提示**：方向 → 方法 → 临门一脚，累计扣分 20/35/45%，随题生成零额外延迟
- **可解释推荐**：难度拟合 + 题材偏好 + 新鲜度 + 质量 + 时效，每条推荐都有理由
- **实时分析**：解题率、提示率、耗时、LLM 成本/延迟、难度漂移榜
- **分级 API 权限**：8 个 scope，Key 只存哈希，敏感操作写审计日志
- **每日挑战**：当天全服同一组题，用日期做确定性种子
- **完整游戏循环**：主菜单 → 闯关 → 结算（评分/段位/连胜实时展示，支持再来一局）
- **断网可玩**：Unity 客户端缓存会话与待提交答案，联网自动重放

## 架构（简版）

```
Unity 客户端 ──HTTPS/X-API-Key──▶ FastAPI ──▶ 领域服务 ──▶ MongoDB
   │                                  │
   │                                  ├─▶ LLMGateway ──▶ DeepSeek
   └─ 离线缓存 / 批量埋点 ────────────┘
```

```
ai-puzzle-forge/
├── server/                 # FastAPI 后端（20 接口 / 53 测试）
│   ├── app/
│   │   ├── main.py         # 应用工厂、中间件、异常处理
│   │   ├── generator.py    # LLM 生成 + 离线锻造 + 质量闸门
│   │   ├── difficulty.py   # Elo 双评分与校准
│   │   ├── sessions.py     # 对局编排、判分、提示经济
│   │   ├── recommend.py    # 可解释推荐
│   │   ├── analytics.py    # 指标与难度漂移
│   │   ├── security.py     # API Key / scope / 限流
│   │   └── routes/         # HTTP 适配层
│   └── tests/
├── unity/                  # Unity 客户端（网络层/状态机/HUD/埋点/离线）
├── docs/                   # 9 篇设计文档
├── scripts/                # 全链路演示 + 难度仿真
└── docker-compose.yml      # API + MongoDB
```

## 快速开始

### 方式一：零依赖（内存存储，30 秒跑起来）

```bash
cd server
pip install -r requirements.txt
cp ../.env.example ../.env
python -m uvicorn app.main:app --port 8077
```

- Swagger：<http://127.0.0.1:8077/docs>
- 启动时自动签发两个开发 Key，写入 `data/issued_keys.json`（已 gitignore）
- 空库自动铺 12 道种子题

```bash
curl -s http://127.0.0.1:8077/v1/health
python scripts/demo_client.py --api-key <unity-key> --admin-key <admin-key>
```

### 方式二：Docker Compose（含 MongoDB）

```bash
cp .env.example .env
docker compose up --build
# API      http://127.0.0.1:8077
# Swagger  http://127.0.0.1:8077/docs
# Mongo    mongodb://localhost:27017
```

### 接入大模型（DeepSeek 默认，兼容 OpenAI）

```bash
# .env —— DeepSeek（OpenAI 兼容接口）
PUZZLEFORGE_LLM_PROVIDER=deepseek
DEEPSEEK_API_KEY=sk-...
DEEPSEEK_MODEL=deepseek-flash
```

也支持 OpenAI 兼容服务：设 `PUZZLEFORGE_LLM_PROVIDER=openai` + `OPENAI_API_KEY` / `OPENAI_MODEL`（如 `gpt-4o`）。

不配置 Key 时自动使用**离线锻造**（真实可解、带三级提示），全部测试与演示均可离线运行。

## API 一览

| 方法 | 路径 | 说明 |
| --- | --- | --- |
| POST | `/v1/puzzles/generate` | 生成一道谜题（可返回解析，需 admin） |
| POST | `/v1/sessions` | 按玩家评分组一局 5 道题 |
| GET | `/v1/sessions/daily` | 当日全服同题的每日挑战 |
| POST | `/v1/sessions/{id}/attempts` | 提交答案，返回评分变化与下一题 |
| POST | `/v1/sessions/{id}/hints` | 解锁下一级提示 |
| GET | `/v1/players/{id}/profile` | 玩家评分 / 段位 / 偏好 |
| GET | `/v1/players/{id}/recommendations` | 可解释推荐 |
| GET | `/v1/puzzle-bank` | 机关谜题库列表（可按等级/房间/机关过滤） |
| GET | `/v1/puzzle-bank/draw` | 按玩家等级抽取不同难度的机关谜题 |
| GET | `/v1/puzzle-bank/rooms/{room}/distribution` | 抽取某个房间的谜题分布 |
| POST | `/v1/events` | 批量埋点 |
| GET | `/v1/analytics/overview` | 看板 |
| GET | `/v1/analytics/calibration` | 难度漂移榜 |
| POST | `/v1/admin/keys` | 签发 Key |

完整契约见 [docs/04-API接口文档.md](docs/04-API接口文档.md) 或运行后的 `/docs`。

```bash
# 一局的最小闭环
KEY=pf_dev_xxx
SESSION=$(curl -s -X POST http://127.0.0.1:8077/v1/sessions \
  -H "X-API-Key: $KEY" -H "Content-Type: application/json" \
  -d '{"player_id":"demo","size":3,"theme":"古墓探险"}')
echo "$SESSION" | python -m json.tool
```

## 测试

```bash
cd server
python -m pytest -q          # 53 passed
```

覆盖：8 种题型 × 3 个难度段的生成与可解性、答案别名归一化、Elo 更新与校准、
提示三级递进与扣分、scope 越权、Key 吊销、完整对局流程、埋点与看板、审计日志。

持续集成模板见 [`deploy/github-actions-ci.yml`](deploy/github-actions-ci.yml)：
复制到 `.github/workflows/ci.yml` 后 GitHub Actions 会自动运行（推送该文件需要带 `workflow` 权限的 token）。

难度算法仿真（不依赖网络/数据库）：

```bash
python scripts/simulate_adaptive.py
```

## 文档

| 文档 | 内容 |
| --- | --- |
| [01 方案总览](docs/01-方案总览.md) | 问题、能力矩阵、选型理由、指标 |
| [02 系统架构](docs/02-系统架构.md) | 架构图、分层、时序、ADR、降级矩阵 |
| [03 数据模型](docs/03-数据模型.md) | 集合字段、索引、聚合管道、生命周期 |
| [04 API 文档](docs/04-API接口文档.md) | 鉴权、20 个接口、错误码、示例 |
| [05 AI 与提示词](docs/05-AI能力与提示词工程.md) | Prompt 工程、质量闸门、成本、评测 |
| [06 难度算法](docs/06-难度自适应算法.md) | Elo 公式、校准、仿真验证 |
| [07 部署运维](docs/07-部署与运维.md) | 三种部署、环境变量、监控、Runbook |
| [08 项目计划](docs/08-项目计划与验收.md) | 里程碑、WBS、验收标准、风险 |
| [09 客户端接入](docs/09-Unity客户端与前端接入.md) | Unity 分层、状态机、埋点字典 |

## 安全说明

- 答案只存服务端，公开接口的结构体中**没有** `answer` 字段；
- API Key 加盐 SHA-256 存储，支持 scope、过期、吊销，管理接口需 `admin`；
- 查看答案写入 `audit_log`，便于追责；
- 生产环境务必关闭 `PUZZLEFORGE_SEED_DEMO_KEY`，并把 `data/` 排除在版本控制外。

## 状态与边界

- ✅ 后端 21 个接口、64 个测试、离线生成器、DeepSeek/GPT-4 生成路径、Elo 算法、推荐、分析、Key 体系、每日挑战
- ✅ Unity 工程（2022.3 LTS 可直接打开，主菜单/闯关/结算三屏 + 每日挑战，`PuzzleForge > Setup Demo Scene` 可一键重建）
- 🔜 向量去重、异步备题队列、A/B 平台、多语言内容包
- 非目标：账号与支付、美术资源生产、实时对战

## License

[MIT](LICENSE) © 2026 PuzzleForge Contributors
