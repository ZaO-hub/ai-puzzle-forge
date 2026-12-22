# 谜题重建 · 第四轮：守夜手记与并行线索链

> **第五轮已更新：** 增加了 Mock deck 与真实后端的“同一周目不重复”选择，并把工具间也做成双线索链。见 [第五轮报告](puzzle-roguelike-report.md)。

| 项 | 值 |
| --- | --- |
| 日期 | 2026-12-22 |
| 上一轮 | [第三轮：镜阵铺量收尾与表现力升级](puzzle-priority-report.md) |
| 目标 | 开始优先级 2：实现守夜手记（线索卡），并做一个由两条独立线索汇合到一个主机关的模板 |
| 范围 | `SceneScript.clues`、`add_clue`、`SceneState.clues`、`clue_slots`、`show_clue`、`signal_room_v1`、`example_multirooms`、手记 UI |

## 1. 守夜手记（线索卡）

### 1.1 数据与运行时

- `SceneScript` 新增 `clues[]`：`{id, title, text, source}`。
- effect 操作集新增 `add_clue`；热点命中后把线索 id 写入本夜手记。
- `SceneState` 增加可选 `clues[]`，`SceneRuntime` 提供 `HasClue`、`GetClueModel`、
  `ClueTotal`、`CollectedClueCount`；快照/恢复会保留已收集线索。
- 手记是按 **本夜** 记录的；重新加载同夜脚本会清空并重新收集，跨夜持久化暂未实现。

### 1.2 Unity UI

- 底栏新增 `手记` 按钮，显示 `手记 已收集/总数`，例如 `手记 2/2`。
- 点击打开全屏 `NotebookOverlay`，按 `【标题】/正文/来源` 展示已收集线索卡；
  没有线索时给出空状态提示。
- 打开机关、触发结局、重开本夜或 M2 锁定输入时，手记弹层会关闭。
- 手记按钮在 M2 隐藏 M1 提示/重开按钮后仍保留，因为它是场景信息的查看入口。

## 2. 并行线索链

### 2.1 生成模板 `signal_room_v1`

现在有两条独立热点线索：

| 热点 | 线索卡 | 来源 |
| --- | --- | --- |
| 值班守则 | 符号盘图例（符号 = 数字） | 值班守则 |
| 航海日志残页 | 刻痕顺序（数字序列） | 航海日志残页 |

两条都来自符号锁 `code` 的派生线索，但被拆成两张卡；`code` 机关设置
`show_clue=false`，所以机关面板不再直接显示图例和顺序。

效果：

- 只看图例：不知道顺序；
- 只看数字序列：不知道数字对应哪个符号；
- 两条都进入手记后，才能推出符号盘的答案。

模板的 `clue_slots` 声明了这两张卡的来源和取值方式；生成报告新增 `clues` 列，可以直接看到
每个 `signal_room_v1` 脚本带有 `clue_code_legend, clue_code_order`。

### 2.2 Unity 演示脚本 `example_multirooms`

第 2 天会加载的多房间示例现在也演示并行链：

- 潮汐室 `tide_note` → 线索卡「闸刀顺序」；
- 配电室 `valve_note` → 线索卡「阀门刻度」；
- 开关顺序和阀门刻度分别来自两个房间，但最终都要满足，才能点亮信号灯。

这样不需要打开生成资源也能在 `Run.unity` 的第 2 天看到手记按钮和两张线索卡。

## 3. 验证结果

### 3.1 后端

```text
cd server
python -m pytest
110 passed
```

新增覆盖：

- `signal_room_v1` 生成两张线索卡；
- 两个热点分别产生 `add_clue` effect；
- `code` 的机关面板线索被抑制；
- 生成报告包含 `clue_ids`；
- 所有模板仍通过校验和离线全量生成。

离线全量生成仍为 `requested 57 / ok 57 / errors 0`，报告见
[nightgen-report.md](nightgen-report.md)。

### 3.2 Unity（隔离副本）

| 验证 | 结果 |
| --- | --- |
| `NightScriptValidationMenu.ValidateNightScriptsBatch` | 25 个夜间脚本，0 errors / 0 warnings |
| `NightRuntimeSelfTests.RunAll` | PASS，127 assertions |
| `NightViewSmokeTests.RunAll` | PASS，44 assertions（含手记打开/关闭/重置） |
| `NightPlayModeSmokeTests.RunBatch` | PASS，28 assertions |
| `RunSelfTests.RunAll` | PASS，278 assertions |
| `RunPlayModeSmokeTests.RunBatch` | PASS，72 assertions |

## 4. 还没做的

1. 手记只在本夜保存，尚未跨夜保留；
2. 线索卡还不能标记“已读/已使用”，也没有把线索和具体机关关联起来的 UI；
3. 优先级 2 的评分改革（首次合理尝试不扣分）和演绎板/约束网格机关还没开始；
4. 音效、震屏等上一轮遗留的表现项仍未补。

## 5. 下一步

继续优先级 2：

- 先把 `DayScore` 的错误惩罚改成“首次合理尝试不扣分”，并补测试；
- 再做一种非锁类机关（演绎板/约束网格）；
- 之后才考虑手记跨夜持久化和线索到机关的引用 UI。
