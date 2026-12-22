# 谜题重建 · 第三轮：镜阵铺量收尾与表现力升级

> **第四轮已更新：** 增加了守夜手记/线索卡与两条线索汇合到符号盘的模板，见 [第四轮报告](puzzle-notebook-report.md)。

| 项 | 值 |
| --- | --- |
| 日期 | 2026-12-22 |
| 上一轮 | [第二轮：镜阵多布局与按 tier 自动选关](puzzle-layout-bank-report.md) |
| 目标 | 完成优先级 0（生成池铺满、tier 4–6、Run 新周目稳定换阵），并推进优先级 1（镜阵表现力） |
| 范围 | `nightgen` 批处理与报告、Night1 高 tier 变体、Mock Run、`MirrorLightPanel` / `MirrorLightSolver` |

## 1. 优先级 0：铺设与验证

### 1.1 批量生成自动铺满镜阵布局

`NightgenService.generate_batch` 现在默认 `fill_layout_bank=True`：

- 若模板的某个 `layout_bank` 在某个 tier 有 N 套布局，批处理的该 tier 实际生成数至少为 N；
- 即使调用方传 `count=1`，`lighthouse_hall_v1` 的每个 tier 也会生成 4 条脚本；
- 布局选择由批处理按 variant 强制轮转，不再依赖 LLM 恰好填出不同 selector；
- 每条机关会写入选中布局的 `layout_id`；
- 生成报告新增 `layouts` 列，直接显示 `t1_a`–`t1_d` 等分布；
- `fill_layout_bank=False` 可关闭自动铺满，便于做单脚本测试。

当前离线全量生成：

```text
requested 57 / ok 57 / errors 0 / llm_calls 0
```

报告文件：[nightgen-report.md](nightgen-report.md)。`lighthouse_hall_v1` 的 tier 1/2/3 都显示了
4 个不同 `layout_id`。

### 1.2 Night1 补到 tier 6

`Resources/night_variants/` 现在包含 tier 1–6 的 Night1 变体；catalog 的 `entries` 共 24 条：

| tier | 布局数 | 网格 | 镜片数 |
| ---: | ---: | --- | ---: |
| 1 | 4 | 4×4 | 3 |
| 2 | 4 | 5×5 | 4 |
| 3 | 4 | 5×5 | 5 |
| 4 | 4 | 5×5 | 6 |
| 5 | 4 | 6×6 | 7 |
| 6 | 4 | 6×6 | 8 |

这些高 tier 布局都通过了唯一解校验。单独打开 `Night1.unity` 时仍只从 tier 1 的 4 个
`variants` 里随机选，避免教学关被高 tier 镜阵替换；`Run.unity` 的 Mock 则按当前 tier 从
`entries` 选择。Mock 新周目会避开上一次同 tier 的选择，并有编辑器自测覆盖。

### 1.3 实际抽到分布

- 后台生成：见 `nightgen-report.md` 的 `layouts` 列；每个 tier 的 4 套都出现了。
- Mock：`RunSelfTests.TestMockTierVariants` 检查 tier 1–6 的镜片数以及两个新周目选择了不同的
  Night1 变体。

## 2. 优先级 1：镜阵表现力

`MirrorLightPanel` 从“亮格子 + 箭头文字”升级为：

- **真实光束线段**：每个路径格按进入/离开方向绘制 `BeamIn` / `BeamOut` 细线，光线穿过镜片的
  拐点可见；
- **镜片图形**：使用可旋转的斜线图形（`/` 与 `\`）替代纯文字，带阴影；
- **旋转过渡**：点击后约 90° 平滑旋转，而不是瞬间换字符；
- **命中反馈**：到达目标后目标格出现脉冲光晕，目标符号缩放并变亮；
- **错误反馈**：确认错误时光束短暂变为红色后恢复；
- **路径完整性**：`MirrorLightSolver.Trace` 的视觉路径现在包含目标格，目标入光段也能画出来。

尚未加入本轮：音效和轻微震屏。它们不阻塞当前表现升级，可在下一轮补。

## 3. 验证结果

### 3.1 后端

```text
cd server
python -m pytest
109 passed
```

新增覆盖：

- `count=1` 生成 lighthouse tier 1 时自动产出 4 个布局；
- 4 个 `layout_id` 全部出现；
- `layout_id` 写入生成报告；
- 旧有 LLM 单脚本测试通过 `fill_layout_bank=False` 保持聚焦。

### 3.2 Unity（隔离副本）

| 验证 | 结果 |
| --- | --- |
| `NightScriptValidationMenu.ValidateNightScriptsBatch` | 25 个夜间脚本，0 errors |
| `NightRuntimeSelfTests.RunAll` | PASS，121 assertions |
| `NightViewSmokeTests.RunAll` | PASS，35 assertions（含光路线段和 3 个镜片图形检查） |
| `NightPlayModeSmokeTests.RunBatch` | PASS，28 assertions |
| `RunSelfTests.RunAll` | PASS，278 assertions（含 tier 4–6 与新周目换阵检查） |
| `RunPlayModeSmokeTests.RunBatch` | PASS，72 assertions |

## 4. 还没做的

1. **镜阵音效与震屏**未做；
2. **生成模板的 tier 4–6 镜阵**未扩展：目前高 tier 只补在 Night1 演示资源中，
   `lighthouse_hall_v1` 的生成池仍为 tier 1–3；
3. 研究里的 **守夜手记、并行线索链、首次合理尝试不扣分、演绎板机关** 尚未开始；
4. 静态 `Night1.unity` 仍只随机 tier 1 变体（这是有意的教学保护）。

## 5. 建议下一步

进入优先级 2：

- 先做守夜手记（线索卡）和一条“A 线信息喂给 B 线”的模板级并行链；
- 把 `DayScore` 中首次合理尝试从错误惩罚里剥离；
- 再补一种非锁类机关（演绎板/约束网格），并保持本轮先有唯一解验证再接 UI。

完整生成报告见 [nightgen-report.md](nightgen-report.md)，本轮代码重点在
`server/app/nightgen/service.py`、`MirrorLightPanel.cs`、`MirrorLightSolver.cs` 和
`Resources/night_catalogs/night1.json`。
