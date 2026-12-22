# 谜题重建 · 第二轮：镜阵多布局与按 tier 自动选关

> **第三轮已更新：** 生成批处理现在自动铺满布局并输出 `layout_ids`；Night1 已补 tier 4–6（6/7/8 面镜）；镜阵表现力已升级。见 [第三轮报告](puzzle-priority-report.md)。本文测试数字为第二轮当时的结果。

| 项 | 值 |
| --- | --- |
| 日期 | 2026-12-22 |
| 上一轮 | [谜题重建 · 第一轮实现报告](puzzle-rebuild-report.md) |
| 目标 | 让镜阵不再是一套固定谜题：模板按 tier 选布局，生成器按变体轮换；Night1 重开时也会换布局 |
| 范围 | `content/templates/lighthouse_hall_v1.json`、`server/app/nightgen/*`、Unity `Night1` 资源与启动器 |

## 1. 后端：按 tier 的布局库

`lighthouse_hall_v1` 的 `lock` 机关现在使用 `layout_bank`，而不是单一的 `params + fixed_answer`：

```json
{
  "layout_bank": {
    "selector_ref": "numbers.mirror_layout",
    "tiers": {
      "1": [
        {"layout_id": "t1_a", "params": {...}, "answer": ["\\", "\\", "/"]},
        {"layout_id": "t1_b", "params": {...}, "answer": ["\\", "\\", "/"]}
      ],
      "2": [...],
      "3": [...]
    }
  }
}
```

当前银行：

| tier | 布局数 | 网格 | 镜片数 | 目标/路径特点 |
| ---: | ---: | --- | ---: | --- |
| 1 | 4 | 4×4 | 3 | 入门，短路径；4 个不同目标/镜位 |
| 2 | 4 | 5×5 | 4 | 中等，路径更长 |
| 3 | 4 | 5×5 | 5 | 高级，多镜转向 |

选择过程：

1. `compose_script` 拿到当前 `tier`；
2. 取 `layout_bank.tiers[tier]`；
3. 读取 `numbers.mirror_layout`（模板里是 0–3 的 integer fill）；
4. 用 `selector % 组长度` 选一套布局；
5. 若某 tier 缺失，模板校验直接报错；composer 也有“最近 tier”的防御性回退；
6. 每套布局在模板校验时都会跑 `mirror.validate_params`：参数合法、光束到达目标、解唯一。

这样做的好处：

- **按 tier 自动选关**：tier 1 不会拿到 5 镜阵，tier 3 也不会只看到 3 镜入门；
- **同 tier 多套**：同一 tier 有 4 个不同镜位/目标，生成多个变体时不会完全重复；
- **可校验**：不是随机拼一个看起来能解的图，而是每个布局先过求解器；
- **可扩展**：以后新增 tier 4–6 只需往 `layout_bank` 追加组和填槽范围，不改机关代码。

## 2. Unity Night1：重开换布局

静态 `night1` 也补了变体：

- `Resources/night_scripts/night1.json`：原来的 tier 1 版本；
- `Resources/night_variants/night1_v2.json`、`night1_v3.json`、`night1_v4.json`：同一故事、同一物品链、不同镜阵；
- `Resources/night_catalogs/night1.json`：四套脚本的目录；
- `NightSceneBootstrap`：启动时读取目录，随机选择一套；并用 `PlayerPrefs` 记住上次选择，尽量不连续重复；
- 显式加载某个 variant（如 `night_scripts/night1_v2`）不会套用目录；
- `NightScriptValidationMenu` 同时扫描 `night_scripts` 和 `night_variants`。

### 2.1 Mock Run 也按 tier 选阵

`Resources/night_catalogs/night1.json` 还包含 `entries`：

| tier | 使用脚本 |
| ---: | --- |
| 1 | `night_scripts/night1`、`night_variants/night1_v2`–`v4` |
| 2 | `night_variants/night1_t2_a`–`d` |
| 3–6 | `night_variants/night1_t3_a`–`d`（tier 4–6 回退到最难档） |

`MockRunApi` 的 `LoadDayScript` 会按当前 `run.state.tier` 从同目录 catalog 的 `entries` 选脚本；
选择用 `run_id + day + tier` 做稳定哈希，所以同一天的 `GetDay`/`CompleteDay` 一致；一次选择会
写进 `PlayerPrefs`，下一次同 tier 的选择会避开它，因此新周目会换阵。`Run.unity` 默认 Mock
模式因此也能看到镜阵随 tier 变化，而不再是固定 `night1`。

因此：

- **单独打开 `Night1.unity` 重开**：从 4 套 tier 1 镜阵中随机选一套，并避免连续重复；
- **打开 `Run.unity` 的 Mock 周目**：`MockRunApi` 按当前 tier 从 tier 1/2/3 变体里选；
- **打开 `Run.unity` 的真实生成内容**：由后端模板的 tier `layout_bank` 决定镜阵；
- **同一个脚本重复加载**：布局不随机变化，保证可复现和可测试。

## 3. 验证结果

### 3.1 后端

```text
cd server
python -m pytest
108 passed
```

新增覆盖：

- `lighthouse_hall_v1` 的 tier 1/2/3 各 4 套布局，全部唯一可解；
- tier 1/2/3 分别选出 3/4/5 镜；
- 同一 tier 下 selector 0–3 选中不同布局；
- selector 越界时在组内按模轮转；
- 原有 6 个模板的批量生成、M3 Run 链路仍通过。

### 3.2 Unity（隔离副本验证）

| 验证 | 结果 |
| --- | --- |
| `NightScriptValidationMenu.ValidateNightScriptsBatch` | 13 个夜间脚本（含 tier 1/2/3 变体），0 errors |
| `NightRuntimeSelfTests.RunAll` | PASS，120 assertions |
| `NightViewSmokeTests.RunAll` | PASS，33 assertions |
| `NightPlayModeSmokeTests.RunBatch` | PASS，28 assertions；实际选中 `night_variants/night1_v3` |
| `RunSelfTests.RunAll` | PASS，274 assertions（含 Mock 按 tier 选阵检查） |
| `RunPlayModeSmokeTests.RunBatch` | PASS，72 assertions |

补充：Night1 启动日志现在会打印选中的 variant，例如：

```text
[PuzzleForge] Selected night variant 'night_variants/night1_v2'.
```

## 4. 还没做的

1. **单独打开 Night1 时只使用 tier 1 的 4 套**；tier 2/3 的 Night1 脚本已经存在供 Mock Run 使用，但 `night1.json` 的 `variants` 列表仍只列 tier 1，避免教学关被高 tier 镜阵替换。
2. **tier 4–6 的 Mock Night1 回退到 tier 3 镜阵**；还没有为 tier 4–6 单独制作 Night1 镜阵布局。
3. **布局库是人工/离线搜索固定的**，没有做“每次实时生成随机镜阵”的算法；这是有意为之——先保证唯一解、难度可控、可测试，再考虑在线生成。
4. **预生成池要显式铺满变体**：生成批处理默认 `count=1`，每个 `(模板, tier, cycle)` 只会产出一个 selector；要用满 4 套同 tier 布局，生产时请用 `--count 4`（或接一个“按布局库数量自动铺满”的批处理策略）。
5. 本轮仍未做研究里的编织型谜题链、守夜手记、失败成本改革和完整难度向量。

## 5. 建议下一步

- 用 `layout_bank` 按 tier 生成 3 套测试脚本，实际试玩 tier 1/2/3 的手感；
- 为 tier 4–6 设计更难的镜阵，或者把同一 `layout_bank` 机制接入其他模板；
- 再把镜阵布局生成做成离线搜索器：给定 tier/网格/镜数，自动找出唯一解布局并写入银行。
