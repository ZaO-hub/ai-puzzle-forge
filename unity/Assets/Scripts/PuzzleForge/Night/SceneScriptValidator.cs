using System;
using System.Collections.Generic;
using System.Globalization;

namespace PuzzleForge.Night
{
    public enum SceneValidationSeverity
    {
        Info,
        Warning,
        Error
    }

    [Serializable]
    public class SceneValidationIssue
    {
        public SceneValidationSeverity severity;
        public string code;
        public string message;
        public string location;

        public override string ToString()
        {
            var prefix = string.IsNullOrEmpty(location) ? "" : location + " — ";
            return "[" + severity + "] " + code + ": " + prefix + message;
        }
    }

    public class SceneValidationReport
    {
        private readonly List<SceneValidationIssue> _issues = new List<SceneValidationIssue>();

        public IList<SceneValidationIssue> Issues { get { return _issues; } }

        public bool HasErrors
        {
            get
            {
                for (var i = 0; i < _issues.Count; i++)
                {
                    if (_issues[i].severity == SceneValidationSeverity.Error)
                    {
                        return true;
                    }
                }
                return false;
            }
        }

        public int ErrorCount { get { return Count(SceneValidationSeverity.Error); } }
        public int WarningCount { get { return Count(SceneValidationSeverity.Warning); } }
        public int InfoCount { get { return Count(SceneValidationSeverity.Info); } }
        public bool IsClean { get { return _issues.Count == 0; } }

        private int Count(SceneValidationSeverity severity)
        {
            var count = 0;
            for (var i = 0; i < _issues.Count; i++)
            {
                if (_issues[i].severity == severity)
                {
                    count++;
                }
            }
            return count;
        }

        public void Add(SceneValidationSeverity severity, string code, string message, string location = null)
        {
            _issues.Add(new SceneValidationIssue
            {
                severity = severity,
                code = code,
                message = message,
                location = location
            });
        }

        public void Error(string code, string message, string location = null)
        {
            Add(SceneValidationSeverity.Error, code, message, location);
        }

        public void Warning(string code, string message, string location = null)
        {
            Add(SceneValidationSeverity.Warning, code, message, location);
        }

        public void Info(string code, string message, string location = null)
        {
            Add(SceneValidationSeverity.Info, code, message, location);
        }

        public string Summary
        {
            get
            {
                return ErrorCount + " error(s), " + WarningCount + " warning(s)";
            }
        }

        public override string ToString()
        {
            if (_issues.Count == 0)
            {
                return "OK — " + Summary;
            }

            var lines = new List<string>();
            for (var i = 0; i < _issues.Count; i++)
            {
                lines.Add(_issues[i].ToString());
            }
            return string.Join(Environment.NewLine, lines.ToArray());
        }
    }

    /// <summary>
    /// Local SceneScript validator used by the editor menu and tests.
    /// Checks structure/references, answer legality, BFS reachability and answer leaks.
    /// </summary>
    public static class SceneScriptValidator
    {
        private const int MaxBfsStates = 100000;
        private const int MaxBfsDepth = 100;
        private const float RectEpsilon = 0.0001f;

        private static readonly string[] KnownKinds = { "pickup", "use_target", "mechanism", "inspect", "goal" };
        private static readonly string[] KnownBackgrounds =
        {
            "lighthouse_hall", "tool_room", "tide_room", "stairwell", "power_room", "signal_room"
        };
        private static readonly string[] KnownMechanismTypes = { "symbol_lock", "switch_sequence", "slider", "mirror_light" };

        private sealed class FlagReference
        {
            public string flag;
            public string location;
        }

        public static SceneValidationReport Validate(SceneScript script, bool runBfs = true)
        {
            var report = new SceneValidationReport();
            if (script == null)
            {
                report.Error("script.null", "SceneScript 为空。");
                return report;
            }

            if (script.schema_version != SceneScriptLoader.SupportedSchemaVersion)
            {
                report.Error("script.schema_version",
                    "schema_version 必须为 " + SceneScriptLoader.SupportedSchemaVersion + "，当前为 " +
                    script.schema_version + "。", "schema_version");
            }
            if (string.IsNullOrEmpty(script.script_id))
            {
                report.Error("script.id", "script_id 不能为空。", "script_id");
            }
            if (script.goals == null || script.goals.Length == 0)
            {
                report.Error("goals.empty", "goals 不能为空。", "goals");
            }

            var itemIds = new HashSet<string>();
            var mechanismIds = new HashSet<string>();
            var mechanisms = new Dictionary<string, Mechanism>();
            var roomIds = new HashSet<string>();
            var hotspotIds = new HashSet<string>();
            var flagProducers = new HashSet<string>();
            var clueIds = new HashSet<string>();
            var clueProducers = new HashSet<string>();
            var clueMechanismRefs = new List<KeyValuePair<string, string>>();
            var itemSources = new HashSet<string>();
            var itemUses = new Dictionary<string, string>();
            var requiresRefs = new List<FlagReference>();
            var forbidsRefs = new List<FlagReference>();
            var referencedMechanisms = new HashSet<string>();
            var hotspotCount = 0;

            // -------------------------------------------------------------- clues
            if (script.clues != null)
            {
                for (var i = 0; i < script.clues.Length; i++)
                {
                    var clue = script.clues[i];
                    var location = "clues[" + i + "]";
                    if (clue == null)
                    {
                        report.Error("clue.null", "线索不能为 null。", location);
                        continue;
                    }
                    if (string.IsNullOrEmpty(clue.id))
                    {
                        report.Error("clue.id", "线索 id 不能为空。", location);
                        continue;
                    }
                    if (!clueIds.Add(clue.id))
                    {
                        report.Error("clue.duplicate", "线索 id 重复：" + clue.id, location);
                    }
                    if (string.IsNullOrEmpty(clue.text))
                    {
                        report.Error("clue.text", "线索 text 不能为空。", location);
                    }
                    if (string.IsNullOrEmpty(clue.mechanism_id))
                    {
                        report.Error("clue.mechanism", "线索需要 mechanism_id。", location);
                    }
                    else
                    {
                        clueMechanismRefs.Add(
                            new KeyValuePair<string, string>(clue.id, clue.mechanism_id));
                    }
                }
            }

            // ------------------------------------------------------------- items
            if (script.items != null)
            {
                for (var i = 0; i < script.items.Length; i++)
                {
                    var item = script.items[i];
                    var location = "items[" + i + "]";
                    if (item == null)
                    {
                        report.Error("item.null", "物品不能为 null。", location);
                        continue;
                    }
                    if (string.IsNullOrEmpty(item.id))
                    {
                        report.Error("item.id", "物品 id 不能为空。", location);
                        continue;
                    }
                    if (!itemIds.Add(item.id))
                    {
                        report.Error("item.duplicate", "物品 id 重复：" + item.id, location);
                    }
                }
            }

            // ---------------------------------------------------------- mechanisms
            if (script.mechanisms != null)
            {
                for (var i = 0; i < script.mechanisms.Length; i++)
                {
                    var mechanism = script.mechanisms[i];
                    var location = "mechanisms[" + i + "]";
                    if (mechanism == null)
                    {
                        report.Error("mechanism.null", "机关不能为 null。", location);
                        continue;
                    }
                    if (string.IsNullOrEmpty(mechanism.id))
                    {
                        report.Error("mechanism.id", "机关 id 不能为空。", location);
                    }
                    else if (!mechanismIds.Add(mechanism.id))
                    {
                        report.Error("mechanism.duplicate", "机关 id 重复：" + mechanism.id, location);
                    }
                    else
                    {
                        mechanisms[mechanism.id] = mechanism;
                    }

                    ValidateMechanism(report, mechanism, location, itemIds, flagProducers, itemSources);
                }
            }

            var clueCardsByMechanism = new Dictionary<string, List<string>>();
            for (var i = 0; i < clueMechanismRefs.Count; i++)
            {
                var reference = clueMechanismRefs[i];
                if (!mechanismIds.Contains(reference.Value))
                {
                    report.Error("clue.mechanism_unknown",
                        "线索引用了不存在的机关：" + reference.Value, "clues");
                    continue;
                }
                List<string> list;
                if (!clueCardsByMechanism.TryGetValue(reference.Value, out list))
                {
                    list = new List<string>();
                    clueCardsByMechanism[reference.Value] = list;
                }
                list.Add(reference.Key);
            }
            if (script.mechanisms != null)
            {
                for (var i = 0; i < script.mechanisms.Length; i++)
                {
                    var mechanism = script.mechanisms[i];
                    if (mechanism == null || string.IsNullOrEmpty(mechanism.id))
                    {
                        continue;
                    }
                    List<string> list;
                    if (clueCardsByMechanism.TryGetValue(mechanism.id, out list) &&
                        mechanism.clue != null && mechanism.clue.Length > 0)
                    {
                        report.Error("mechanism.clue_duplicate",
                            "机关同时有手记线索卡和面板线索：" + mechanism.id, "mechanisms");
                    }
                }
            }

            // ----------------------------------------------------- rooms / hotspots
            if (script.rooms == null || script.rooms.Length == 0)
            {
                report.Error("rooms.empty", "至少需要一个房间。", "rooms");
            }
            else
            {
                for (var r = 0; r < script.rooms.Length; r++)
                {
                    var room = script.rooms[r];
                    var roomLocation = "rooms[" + r + "]";
                    if (room == null)
                    {
                        report.Error("room.null", "房间不能为 null。", roomLocation);
                        continue;
                    }
                    if (string.IsNullOrEmpty(room.id))
                    {
                        report.Error("room.id", "房间 id 不能为空。", roomLocation);
                    }
                    else if (!roomIds.Add(room.id))
                    {
                        report.Error("room.duplicate", "房间 id 重复：" + room.id, roomLocation);
                    }
                    if (!Contains(KnownBackgrounds, room.background))
                    {
                        report.Warning("room.background",
                            "未知背景 \"" + room.background + "\"，运行时使用通用剪影占位。", roomLocation);
                    }

                    if (room.hotspots == null)
                    {
                        continue;
                    }

                    for (var h = 0; h < room.hotspots.Length; h++)
                    {
                        var hotspot = room.hotspots[h];
                        var location = roomLocation + ".hotspots[" + h + "]";
                        if (hotspot == null)
                        {
                            report.Error("hotspot.null", "热点不能为 null。", location);
                            continue;
                        }

                        hotspotCount++;
                        if (string.IsNullOrEmpty(hotspot.id))
                        {
                            report.Error("hotspot.id", "热点 id 不能为空。", location);
                        }
                        else if (!hotspotIds.Add(hotspot.id))
                        {
                            report.Error("hotspot.duplicate", "热点 id 重复：" + hotspot.id, location);
                        }
                        if (string.IsNullOrEmpty(hotspot.label) && hotspot.kind != "inspect" &&
                            hotspot.kind != "goal")
                        {
                            // inspect/goal hotspots may be purely decorative (for example a glow overlay).
                            report.Warning("hotspot.label", "热点没有 label。", location);
                        }
                        if (!Contains(KnownKinds, hotspot.kind))
                        {
                            report.Error("hotspot.kind", "未知热点 kind：" + hotspot.kind, location);
                        }

                        ValidateRect(report, hotspot, location);
                        ValidateVisual(report, hotspot, location);
                        CollectFlagRefs(hotspot.requires, requiresRefs, location + ".requires");
                        CollectFlagRefs(hotspot.forbids, forbidsRefs, location + ".forbids");
                        CheckEffects(report, hotspot.effects, location + ".effects", itemIds, flagProducers,
                            itemSources, itemUses, clueIds, clueProducers);

                        if (hotspot.kind == "mechanism")
                        {
                            if (string.IsNullOrEmpty(hotspot.mechanism_id))
                            {
                                report.Error("hotspot.mechanism_id", "mechanism 热点缺少 mechanism_id。", location);
                            }
                            else if (!mechanismIds.Contains(hotspot.mechanism_id))
                            {
                                report.Error("hotspot.mechanism_id",
                                    "引用了不存在的机关：" + hotspot.mechanism_id, location);
                            }
                            else
                            {
                                referencedMechanisms.Add(hotspot.mechanism_id);
                            }
                        }
                        else if (!string.IsNullOrEmpty(hotspot.mechanism_id))
                        {
                            report.Warning("hotspot.mechanism_id",
                                "只有 kind=mechanism 的热点才会使用 mechanism_id。", location);
                        }

                        if (hotspot.rules == null)
                        {
                            continue;
                        }
                        if (hotspot.rules.Length > 0 && hotspot.kind != "use_target")
                        {
                            report.Warning("hotspot.rules", "只有 use_target 热点会匹配 rules。", location);
                        }

                        for (var ruleIndex = 0; ruleIndex < hotspot.rules.Length; ruleIndex++)
                        {
                            var rule = hotspot.rules[ruleIndex];
                            var ruleLocation = location + ".rules[" + ruleIndex + "]";
                            if (rule == null)
                            {
                                report.Error("rule.null", "规则不能为 null。", ruleLocation);
                                continue;
                            }
                            CollectFlagRefs(rule.requires, requiresRefs, ruleLocation + ".requires");
                            CollectFlagRefs(rule.forbids, forbidsRefs, ruleLocation + ".forbids");

                            if (rule.accepts != null)
                            {
                                for (var a = 0; a < rule.accepts.Length; a++)
                                {
                                    var itemId = rule.accepts[a];
                                    if (string.IsNullOrEmpty(itemId))
                                    {
                                        report.Error("rule.accepts", "accepts 中存在空物品 id。", ruleLocation);
                                        continue;
                                    }
                                    if (!itemIds.Contains(itemId))
                                    {
                                        report.Error("rule.accepts",
                                            "accepts 引用了不存在的物品：" + itemId, ruleLocation);
                                    }
                                    if (!itemUses.ContainsKey(itemId))
                                    {
                                        itemUses[itemId] = ruleLocation + ".accepts";
                                    }
                                }
                            }

                            CheckEffects(report, rule.effects, ruleLocation + ".effects", itemIds, flagProducers,
                                itemSources, itemUses, clueIds, clueProducers);
                        }
                    }
                }
            }

            // goals must be producible
            if (script.goals != null)
            {
                for (var i = 0; i < script.goals.Length; i++)
                {
                    var goal = script.goals[i];
                    if (string.IsNullOrEmpty(goal))
                    {
                        report.Error("goal.empty", "goals 中存在空状态位。", "goals[" + i + "]");
                    }
                    else if (!flagProducers.Contains(goal))
                    {
                        report.Error("goal.unproducible",
                            "目标状态位从未被 set_flag 或机关 reward 设置：" + goal, "goals[" + i + "]");
                    }
                }
            }

            for (var i = 0; i < requiresRefs.Count; i++)
            {
                if (!flagProducers.Contains(requiresRefs[i].flag))
                {
                    report.Error("flag.requires.unproducible",
                        "requires 状态位从未被设置：" + requiresRefs[i].flag, requiresRefs[i].location);
                }
            }
            for (var i = 0; i < forbidsRefs.Count; i++)
            {
                if (!flagProducers.Contains(forbidsRefs[i].flag))
                {
                    report.Warning("flag.forbids.unproducible",
                        "forbids 状态位从未被设置，该条件恒为真：" + forbidsRefs[i].flag, forbidsRefs[i].location);
                }
            }

            foreach (var pair in itemUses)
            {
                if (!itemSources.Contains(pair.Key))
                {
                    report.Error("item.no_source",
                        "物品被接受或消耗，但从未被 give_item/reward 给予：" + pair.Key, pair.Value);
                }
            }
            foreach (var itemId in itemIds)
            {
                if (!itemSources.Contains(itemId))
                {
                    report.Error("item.unobtainable",
                        "物品定义从未被 give_item/reward 给予：" + itemId, "items");
                }
            }
            foreach (var mechanismId in mechanismIds)
            {
                if (!referencedMechanisms.Contains(mechanismId))
                {
                    report.Warning("mechanism.unreferenced",
                        "机关没有被任何 mechanism 热点引用：" + mechanismId, "mechanisms");
                }
            }

            foreach (var clueId in clueIds)
            {
                if (!clueProducers.Contains(clueId))
                {
                    report.Error("clue.unproducible", "线索没有被任何 add_clue 效果收集：" + clueId, "clues");
                }
            }

            // hint/narrative sanity
            if (script.narrative == null)
            {
                report.Warning("narrative.missing", "缺少 narrative。", "narrative");
            }
            else
            {
                if (script.narrative.hints == null || script.narrative.hints.Length != 3)
                {
                    report.Warning("narrative.hints",
                        "提示应为 3 级，当前为 " +
                        (script.narrative.hints == null ? 0 : script.narrative.hints.Length) + " 级。",
                        "narrative.hints");
                }
            }

            CheckAnswerLeaks(report, script, mechanisms);

            if (script.meta != null)
            {
                var roomCount = script.rooms == null ? 0 : script.rooms.Length;
                if (script.meta.room_count != roomCount)
                {
                    report.Warning("meta.room_count",
                        "meta.room_count=" + script.meta.room_count + "，实际房间数为 " + roomCount + "。", "meta");
                }
                if (script.meta.hotspot_count != hotspotCount)
                {
                    report.Warning("meta.hotspot_count",
                        "meta.hotspot_count=" + script.meta.hotspot_count + "，实际热点数为 " + hotspotCount + "。",
                        "meta");
                }
            }

            // BFS only runs on structurally valid scripts so errors are actionable.
            if (runBfs && !report.HasErrors)
            {
                CheckReachability(report, script, mechanisms, itemIds);
            }

            return report;
        }

        // ------------------------------------------------------------ validation

        private static void ValidateMechanism(SceneValidationReport report, Mechanism mechanism, string location,
            HashSet<string> itemIds, HashSet<string> flagProducers, HashSet<string> itemSources)
        {
            if (!Contains(KnownMechanismTypes, mechanism.type))
            {
                report.Error("mechanism.type", "未知机关类型：" + mechanism.type, location);
                return;
            }
            if (mechanism.reward == null)
            {
                report.Warning("mechanism.reward", "机关没有 reward。", location);
            }
            else
            {
                if (mechanism.reward.flags != null)
                {
                    for (var i = 0; i < mechanism.reward.flags.Length; i++)
                    {
                        if (string.IsNullOrEmpty(mechanism.reward.flags[i]))
                        {
                            report.Error("reward.flag", "reward.flags 中存在空状态位。", location + ".reward");
                        }
                        else
                        {
                            flagProducers.Add(mechanism.reward.flags[i]);
                        }
                    }
                }
                if (mechanism.reward.items != null)
                {
                    for (var i = 0; i < mechanism.reward.items.Length; i++)
                    {
                        var itemId = mechanism.reward.items[i];
                        if (string.IsNullOrEmpty(itemId))
                        {
                            report.Error("reward.item", "reward.items 中存在空物品 id。", location + ".reward");
                        }
                        else if (!itemIds.Contains(itemId))
                        {
                            report.Error("reward.item", "reward.items 引用了不存在的物品：" + itemId,
                                location + ".reward");
                        }
                        else
                        {
                            itemSources.Add(itemId);
                        }
                    }
                }
            }

            if (mechanism.clue != null)
            {
                for (var i = 0; i < mechanism.clue.Length; i++)
                {
                    if (string.IsNullOrEmpty(mechanism.clue[i]))
                    {
                        report.Error("mechanism.clue", "clue 不能包含空行。", location);
                    }
                }
                if (mechanism.answer != null && mechanism.answer.Length >= 2)
                {
                    var joined = string.Concat(mechanism.answer);
                    if (!string.IsNullOrEmpty(joined))
                    {
                        for (var i = 0; i < mechanism.clue.Length; i++)
                        {
                            if (!string.IsNullOrEmpty(mechanism.clue[i]) &&
                                mechanism.clue[i].Contains(joined))
                            {
                                report.Error("mechanism.clue", "clue 不得直接包含完整答案。", location);
                            }
                        }
                    }
                }
            }

            var p = mechanism.@params;
            if (p == null)
            {
                report.Error("mechanism.params", "缺少 params。", location + ".params");
                return;
            }

            switch (mechanism.type)
            {
                case "symbol_lock":
                    if (p.slots <= 0)
                    {
                        report.Error("symbol_lock.slots", "slots 必须大于 0。", location + ".params");
                    }
                    if (p.symbols == null || p.symbols.Length == 0)
                    {
                        report.Error("symbol_lock.symbols", "symbols 不能为空。", location + ".params");
                    }
                    if (mechanism.answer == null)
                    {
                        report.Error("symbol_lock.answer", "answer 不能为空。", location);
                    }
                    else
                    {
                        if (mechanism.answer.Length != p.slots)
                        {
                            report.Error("symbol_lock.answer",
                                "answer 长度(" + mechanism.answer.Length + ")必须等于 slots(" + p.slots + ")。",
                                location);
                        }
                        for (var i = 0; i < mechanism.answer.Length; i++)
                        {
                            if (p.symbols == null || !Contains(p.symbols, mechanism.answer[i]))
                            {
                                report.Error("symbol_lock.answer",
                                    "answer 中的符号不在 symbols 中：" + mechanism.answer[i], location);
                            }
                        }
                    }
                    break;

                case "switch_sequence":
                    if (p.switches == null || p.switches.Length == 0)
                    {
                        report.Error("switch_sequence.switches", "switches 不能为空。", location + ".params");
                    }
                    else
                    {
                        var ids = new HashSet<string>();
                        for (var i = 0; i < p.switches.Length; i++)
                        {
                            var sw = p.switches[i];
                            if (sw == null || string.IsNullOrEmpty(sw.id))
                            {
                                report.Error("switch_sequence.switch_id", "开关 id 不能为空。", location + ".params");
                            }
                            else if (!ids.Add(sw.id))
                            {
                                report.Error("switch_sequence.switch_id",
                                    "开关 id 重复：" + sw.id, location + ".params");
                            }
                        }
                    }
                    if (p.length <= 0)
                    {
                        report.Error("switch_sequence.length", "length 必须大于 0。", location + ".params");
                    }
                    if (mechanism.answer == null)
                    {
                        report.Error("switch_sequence.answer", "answer 不能为空。", location);
                    }
                    else
                    {
                        if (mechanism.answer.Length != p.length)
                        {
                            report.Error("switch_sequence.answer",
                                "answer 长度(" + mechanism.answer.Length + ")必须等于 length(" + p.length + ")。",
                                location);
                        }
                        for (var i = 0; i < mechanism.answer.Length; i++)
                        {
                            if (!SwitchExists(p.switches, mechanism.answer[i]))
                            {
                                report.Error("switch_sequence.answer",
                                    "answer 引用了不存在的开关：" + mechanism.answer[i], location);
                            }
                        }
                    }
                    break;

                case "slider":
                    if (!(p.min < p.max))
                    {
                        report.Error("slider.range", "min 必须小于 max。", location + ".params");
                    }
                    if (!(p.step > 0f))
                    {
                        report.Error("slider.step", "step 必须大于 0。", location + ".params");
                    }
                    if (mechanism.answer == null || mechanism.answer.Length != 1)
                    {
                        report.Error("slider.answer", "slider 的 answer 必须是长度为 1 的数值字符串数组。", location);
                    }
                    else
                    {
                        double value;
                        if (!double.TryParse(mechanism.answer[0], NumberStyles.Float,
                                CultureInfo.InvariantCulture, out value))
                        {
                            report.Error("slider.answer", "slider 的 answer 不是数值：" + mechanism.answer[0],
                                location);
                        }
                        else
                        {
                            if (value < p.min - 1e-4 || value > p.max + 1e-4)
                            {
                                report.Error("slider.answer",
                                    "slider 的 answer 超出 [min, max] 范围：" + mechanism.answer[0], location);
                            }
                            if (p.step > 0f)
                            {
                                var steps = (value - p.min) / p.step;
                                if (Math.Abs(steps - Math.Round(steps)) > 0.001d)
                                {
                                    report.Warning("slider.answer",
                                        "slider 的 answer 不在步进点上：" + mechanism.answer[0], location);
                                }
                            }
                        }
                    }
                    break;

                case "mirror_light":
                    if (p.cols <= 0 || p.rows <= 0)
                    {
                        report.Error("mirror_light.grid", "cols/rows 必须大于 0。", location + ".params");
                    }
                    if (p.cols > 8 || p.rows > 8 || p.cols * p.rows > 49)
                    {
                        report.Error("mirror_light.grid", "镜阵网格过大；当前面板上限为 7×7 或 49 格。",
                            location + ".params");
                    }
                    if (p.start == null)
                    {
                        report.Error("mirror_light.start", "start 缺失。", location + ".params");
                    }
                    if (p.target == null)
                    {
                        report.Error("mirror_light.target", "target 缺失。", location + ".params");
                    }
                    if (p.start != null && p.target != null &&
                        p.start.row == p.target.row && p.start.col == p.target.col)
                    {
                        report.Error("mirror_light.start", "start 与 target 不能是同一格。", location + ".params");
                    }
                    if (p.mirrors == null || p.mirrors.Length == 0)
                    {
                        report.Error("mirror_light.mirrors", "至少需要一面可旋转镜片。", location + ".params");
                    }
                    else if (p.mirrors.Length > 10)
                    {
                        report.Error("mirror_light.mirrors", "镜片数量超过 10 面，当前求解/面板不支持。",
                            location + ".params");
                    }
                    if (p.mirrors != null)
                    {
                        var cells = new HashSet<int>();
                        var ids = new HashSet<string>();
                        for (var i = 0; i < p.mirrors.Length; i++)
                        {
                            var mirror = p.mirrors[i];
                            if (mirror == null || string.IsNullOrEmpty(mirror.id))
                            {
                                report.Error("mirror_light.mirror", "镜片需要 id。", location + ".params");
                                continue;
                            }
                            if (!ids.Add(mirror.id))
                            {
                                report.Error("mirror_light.mirror", "镜片 id 重复：" + mirror.id, location + ".params");
                            }
                            if (mirror.row < 0 || mirror.row >= p.rows || mirror.col < 0 || mirror.col >= p.cols)
                            {
                                report.Error("mirror_light.mirror", "镜片超出网格：" + mirror.id,
                                    location + ".params");
                                continue;
                            }
                            var cell = (mirror.row * p.cols) + mirror.col;
                            if (!cells.Add(cell))
                            {
                                report.Error("mirror_light.mirror", "镜片位置重复：" + mirror.id,
                                    location + ".params");
                            }
                            if (p.start != null && mirror.row == p.start.row && mirror.col == p.start.col)
                            {
                                report.Error("mirror_light.mirror", "镜片不能放在 start 上：" + mirror.id,
                                    location + ".params");
                            }
                            if (p.target != null && mirror.row == p.target.row && mirror.col == p.target.col)
                            {
                                report.Error("mirror_light.mirror", "镜片不能放在 target 上：" + mirror.id,
                                    location + ".params");
                            }
                        }
                    }
                    if (p.start != null)
                    {
                        if (p.start.row < 0 || p.start.row >= p.rows || p.start.col < 0 || p.start.col >= p.cols)
                        {
                            report.Error("mirror_light.start", "start 超出网格。", location + ".params");
                        }
                        if (p.start.dir != "N" && p.start.dir != "E" && p.start.dir != "S" &&
                            p.start.dir != "W")
                        {
                            report.Error("mirror_light.start", "start.dir 必须是 N/E/S/W。", location + ".params");
                        }
                    }
                    if (p.target != null &&
                        (p.target.row < 0 || p.target.row >= p.rows || p.target.col < 0 || p.target.col >= p.cols))
                    {
                        report.Error("mirror_light.target", "target 超出网格。", location + ".params");
                    }
                    if (mechanism.answer == null || p.mirrors == null ||
                        mechanism.answer.Length != p.mirrors.Length)
                    {
                        report.Error("mirror_light.answer", "answer 长度必须等于镜片数量。", location);
                    }
                    else
                    {
                        for (var i = 0; i < mechanism.answer.Length; i++)
                        {
                            if (mechanism.answer[i] != "/" && mechanism.answer[i] != "\\")
                            {
                                report.Error("mirror_light.answer",
                                    "answer 只能包含 '/' 或 '\\\\'。", location);
                            }
                        }
                        if (p.start != null && p.target != null && p.mirrors.Length > 0 &&
                            !MirrorLightSolver.IsSolved(p, mechanism.answer))
                        {
                            report.Error("mirror_light.answer", "answer 无法让光束到达 target。", location);
                        }
                        else if (p.start != null && p.target != null && p.mirrors.Length > 0 &&
                                 MirrorLightSolver.SolutionCount(p, 2) > 1)
                        {
                            report.Error("mirror_light.answer", "镜阵存在多个解，答案不唯一。", location);
                        }
                    }
                    break;
            }
        }

        private static void ValidateRect(SceneValidationReport report, Hotspot hotspot, string location)
        {
            var rect = hotspot.rect;
            if (rect == null || rect.Length != 4)
            {
                report.Error("hotspot.rect", "rect 必须是长度 4 的归一化数组 [x,y,w,h]。", location);
                return;
            }
            for (var i = 0; i < rect.Length; i++)
            {
                if (float.IsNaN(rect[i]) || float.IsInfinity(rect[i]))
                {
                    report.Error("hotspot.rect", "rect 包含非有限数值。", location);
                    return;
                }
            }
            if (rect[0] < -RectEpsilon || rect[1] < -RectEpsilon ||
                rect[0] + rect[2] > 1f + RectEpsilon || rect[1] + rect[3] > 1f + RectEpsilon)
            {
                report.Error("hotspot.rect", "rect 超出 0..1 范围。", location);
            }
            if (rect[2] <= 0f || rect[3] <= 0f)
            {
                report.Error("hotspot.rect", "rect 的 width/height 必须大于 0。", location);
            }
        }

        private static void ValidateVisual(SceneValidationReport report, Hotspot hotspot, string location)
        {
            var visual = hotspot.visual;
            if (visual == null)
            {
                return;
            }

            var visualLocation = location + ".visual";
            ValidateVisualFields(report, visual.shape, visual.color, visual.glyph, visual.glyph_size,
                visualLocation, false);

            if (visual.parts == null)
            {
                return;
            }
            for (var i = 0; i < visual.parts.Length; i++)
            {
                var part = visual.parts[i];
                var partLocation = visualLocation + ".parts[" + i + "]";
                if (part == null)
                {
                    report.Error("visual.part.null", "visual.parts 中不能有 null。", partLocation);
                    continue;
                }

                ValidateVisualFields(report, part.shape, part.color, part.glyph, part.glyph_size,
                    partLocation, true);
                ValidateVisualVector(report, part.offset, false, "visual.part.offset",
                    "offset 必须是长度 2 的像素坐标 [x,y]。", partLocation);
                ValidateVisualVector(report, part.size, true, "visual.part.size",
                    "size 必须是长度 2 且大于 0 的像素尺寸 [w,h]。", partLocation);
            }
        }

        private static void ValidateVisualFields(SceneValidationReport report, string shape, string color, string glyph,
            int glyphSize, string location, bool requireShape)
        {
            if (!string.IsNullOrEmpty(shape) && !IsKnownVisualShape(shape))
            {
                report.Error("visual.shape", "visual.shape 必须是 rect/circle/glyph/glow。", location);
            }
            if (requireShape && string.IsNullOrEmpty(shape))
            {
                report.Error("visual.shape", "visual.parts 中的每个部件都必须指定 shape。", location);
            }
            if (shape == "glyph" && string.IsNullOrEmpty(glyph))
            {
                report.Error("visual.glyph", "shape=glyph 时 glyph 不能为空。", location);
            }
            if (glyphSize < 0)
            {
                report.Error("visual.glyph_size", "glyph_size 不能为负数。", location);
            }
            if (!string.IsNullOrEmpty(color) && !IsValidColor(color))
            {
                report.Error("visual.color", "颜色必须是 #RRGGBB 或 #RRGGBBAA：" + color, location);
            }
        }

        private static void ValidateVisualVector(SceneValidationReport report, float[] values, bool positive,
            string code, string message, string location)
        {
            if (values == null || values.Length == 0)
            {
                return;
            }
            if (values.Length != 2 || float.IsNaN(values[0]) || float.IsInfinity(values[0]) ||
                float.IsNaN(values[1]) || float.IsInfinity(values[1]))
            {
                report.Error(code, message, location);
                return;
            }
            if (positive && (values[0] <= 0f || values[1] <= 0f))
            {
                report.Error(code, message, location);
            }
        }

        private static bool IsKnownVisualShape(string shape)
        {
            return shape == "rect" || shape == "circle" || shape == "glyph" || shape == "glow";
        }

        private static void CollectFlagRefs(string[] flags, List<FlagReference> target, string location)
        {
            if (flags == null)
            {
                return;
            }
            for (var i = 0; i < flags.Length; i++)
            {
                if (string.IsNullOrEmpty(flags[i]))
                {
                    target.Add(new FlagReference { flag = "", location = location + "[" + i + "]" });
                }
                else
                {
                    target.Add(new FlagReference { flag = flags[i], location = location + "[" + i + "]" });
                }
            }
        }

        private static void CheckEffects(SceneValidationReport report, Effect[] effects, string location,
            HashSet<string> itemIds, HashSet<string> flagProducers, HashSet<string> itemSources,
            Dictionary<string, string> itemUses, HashSet<string> clueIds, HashSet<string> clueProducers)
        {
            if (effects == null)
            {
                return;
            }
            for (var i = 0; i < effects.Length; i++)
            {
                var effect = effects[i];
                var effectLocation = location + "[" + i + "]";
                if (effect == null)
                {
                    report.Error("effect.null", "effect 不能为 null。", effectLocation);
                    continue;
                }
                switch (effect.op)
                {
                    case "give_item":
                        if (string.IsNullOrEmpty(effect.item))
                        {
                            report.Error("effect.item", "give_item 缺少 item。", effectLocation);
                        }
                        else if (!itemIds.Contains(effect.item))
                        {
                            report.Error("effect.item", "give_item 引用了不存在的物品：" + effect.item, effectLocation);
                        }
                        else
                        {
                            itemSources.Add(effect.item);
                        }
                        break;

                    case "consume_item":
                        if (string.IsNullOrEmpty(effect.item))
                        {
                            report.Error("effect.item", "consume_item 缺少 item。", effectLocation);
                        }
                        else if (!itemIds.Contains(effect.item))
                        {
                            report.Error("effect.item", "consume_item 引用了不存在的物品：" + effect.item, effectLocation);
                        }
                        else if (!itemUses.ContainsKey(effect.item))
                        {
                            itemUses[effect.item] = effectLocation;
                        }
                        break;

                    case "consume_selected":
                        break;

                    case "set_flag":
                        if (string.IsNullOrEmpty(effect.flag))
                        {
                            report.Error("effect.flag", "set_flag 缺少 flag。", effectLocation);
                        }
                        else
                        {
                            flagProducers.Add(effect.flag);
                        }
                        break;

                    case "clear_flag":
                        if (string.IsNullOrEmpty(effect.flag))
                        {
                            report.Error("effect.flag", "clear_flag 缺少 flag。", effectLocation);
                        }
                        break;

                    case "message":
                        if (string.IsNullOrEmpty(effect.text))
                        {
                            report.Error("effect.text", "message 缺少 text。", effectLocation);
                        }
                        break;

                    case "add_clue":
                        if (string.IsNullOrEmpty(effect.clue))
                        {
                            report.Error("effect.clue", "add_clue 缺少 clue。", effectLocation);
                        }
                        else if (!clueIds.Contains(effect.clue))
                        {
                            report.Error("effect.clue", "add_clue 引用了不存在的线索：" + effect.clue, effectLocation);
                        }
                        else
                        {
                            clueProducers.Add(effect.clue);
                        }
                        break;

                    default:
                        report.Error("effect.op", "未知 effect op：" + effect.op, effectLocation);
                        break;
                }
            }
        }

        private static void CheckAnswerLeaks(SceneValidationReport report, SceneScript script,
            Dictionary<string, Mechanism> mechanisms)
        {
            if (script.narrative == null)
            {
                return;
            }

            var texts = new List<KeyValuePair<string, string>>
            {
                new KeyValuePair<string, string>("narrative.intro", script.narrative.intro)
            };
            if (script.narrative.hints != null)
            {
                for (var i = 0; i < script.narrative.hints.Length && i < 2; i++)
                {
                    texts.Add(new KeyValuePair<string, string>("narrative.hints[" + i + "]", script.narrative.hints[i]));
                }
            }

            foreach (var pair in mechanisms)
            {
                var tokens = CollectAnswerTokens(pair.Value);
                for (var t = 0; t < tokens.Count; t++)
                {
                    var token = tokens[t];
                    if (string.IsNullOrEmpty(token))
                    {
                        continue;
                    }
                    for (var x = 0; x < texts.Count; x++)
                    {
                        if (string.IsNullOrEmpty(texts[x].Value))
                        {
                            continue;
                        }
                        if (texts[x].Value.IndexOf(token, StringComparison.OrdinalIgnoreCase) >= 0)
                        {
                            report.Error("answer.leak",
                                "文本包含机关 " + pair.Key + " 的答案片段 \"" + token + "\"。", texts[x].Key);
                        }
                    }
                }
            }
        }

        private static List<string> CollectAnswerTokens(Mechanism mechanism)
        {
            var tokens = new List<string>();
            if (mechanism == null || mechanism.answer == null || mechanism.answer.Length == 0)
            {
                return tokens;
            }

            for (var i = 0; i < mechanism.answer.Length; i++)
            {
                AddToken(tokens, mechanism.answer[i]);
            }

            if (mechanism.type == "switch_sequence" && mechanism.@params != null &&
                mechanism.@params.switches != null)
            {
                var labels = new List<string>();
                for (var i = 0; i < mechanism.answer.Length; i++)
                {
                    var sw = FindSwitch(mechanism.@params.switches, mechanism.answer[i]);
                    if (sw != null)
                    {
                        AddToken(tokens, sw.id);
                        AddToken(tokens, sw.label);
                        labels.Add(string.IsNullOrEmpty(sw.label) ? sw.id : sw.label);
                    }
                }
                AddJoinedTokens(tokens, labels);
            }
            else if (mechanism.type != "slider")
            {
                AddJoinedTokens(tokens, new List<string>(mechanism.answer));
            }

            return tokens;
        }

        private static void AddJoinedTokens(List<string> tokens, List<string> parts)
        {
            if (parts == null || parts.Count < 2)
            {
                return;
            }
            AddToken(tokens, string.Join("", parts.ToArray()));
            AddToken(tokens, string.Join(" ", parts.ToArray()));
            AddToken(tokens, string.Join("→", parts.ToArray()));
            AddToken(tokens, string.Join("、", parts.ToArray()));
        }

        private static void AddToken(List<string> tokens, string token)
        {
            if (!string.IsNullOrEmpty(token) && !tokens.Contains(token))
            {
                tokens.Add(token);
            }
        }

        // ------------------------------------------------------------------ BFS

        private sealed class SearchState
        {
            public HashSet<string> flags = new HashSet<string>();
            public HashSet<string> inventory = new HashSet<string>();
            public HashSet<string> solved = new HashSet<string>();
            public int depth;

            public SearchState Clone()
            {
                var copy = new SearchState();
                foreach (var flag in flags) copy.flags.Add(flag);
                foreach (var item in inventory) copy.inventory.Add(item);
                foreach (var mechanism in solved) copy.solved.Add(mechanism);
                copy.depth = depth;
                return copy;
            }

            public string Key()
            {
                var flags = new List<string>(this.flags);
                flags.Sort(StringComparer.Ordinal);
                var inventory = new List<string>(this.inventory);
                inventory.Sort(StringComparer.Ordinal);
                var solved = new List<string>(this.solved);
                solved.Sort(StringComparer.Ordinal);
                return string.Join("\u001f", flags.ToArray()) + "\u001e" +
                       string.Join("\u001f", inventory.ToArray()) + "\u001e" +
                       string.Join("\u001f", solved.ToArray());
            }

            public bool SameAs(SearchState other)
            {
                return flags.SetEquals(other.flags) && inventory.SetEquals(other.inventory) &&
                       solved.SetEquals(other.solved);
            }
        }

        private static void CheckReachability(SceneValidationReport report, SceneScript script,
            Dictionary<string, Mechanism> mechanisms, HashSet<string> itemIds)
        {
            var start = new SearchState();
            var queue = new Queue<SearchState>();
            var visited = new HashSet<string>();
            queue.Enqueue(start);
            visited.Add(start.Key());

            var reachedGoal = false;
            var limitReached = false;
            var reachableSolved = new HashSet<string>();
            var reachableItems = new HashSet<string>();
            var stateCount = 0;

            while (queue.Count > 0)
            {
                if (stateCount >= MaxBfsStates)
                {
                    limitReached = true;
                    break;
                }

                var state = queue.Dequeue();
                stateCount++;

                var goalsSatisfied = true;
                for (var i = 0; i < script.goals.Length; i++)
                {
                    if (!state.flags.Contains(script.goals[i]))
                    {
                        goalsSatisfied = false;
                        break;
                    }
                }
                if (goalsSatisfied)
                {
                    reachedGoal = true;
                }

                foreach (var item in state.inventory)
                {
                    reachableItems.Add(item);
                }
                foreach (var mechanismId in state.solved)
                {
                    reachableSolved.Add(mechanismId);
                }

                if (state.depth >= MaxBfsDepth)
                {
                    continue;
                }

                for (var r = 0; r < script.rooms.Length; r++)
                {
                    var room = script.rooms[r];
                    if (room == null || room.hotspots == null)
                    {
                        continue;
                    }
                    for (var h = 0; h < room.hotspots.Length; h++)
                    {
                        var hotspot = room.hotspots[h];
                        if (hotspot == null || !BfsVisible(hotspot, state))
                        {
                            continue;
                        }

                        if (hotspot.kind == "mechanism")
                        {
                            Mechanism mechanism;
                            if (hotspot.mechanism_id == null ||
                                !mechanisms.TryGetValue(hotspot.mechanism_id, out mechanism) ||
                                state.solved.Contains(mechanism.id))
                            {
                                continue;
                            }

                            var next = state.Clone();
                            next.solved.Add(mechanism.id);
                            if (mechanism.reward != null)
                            {
                                ApplyBfsFlagsAndItems(mechanism.reward.flags, mechanism.reward.items, next);
                            }
                            next.depth = state.depth + 1;
                            if (!next.SameAs(state) && visited.Add(next.Key()))
                            {
                                queue.Enqueue(next);
                            }
                        }
                        else if (hotspot.kind == "use_target")
                        {
                            // Candidate selection: no item, then every inventory item.
                            TryBfsUseTarget(hotspot, null, state, queue, visited);
                            foreach (var itemId in state.inventory)
                            {
                                TryBfsUseTarget(hotspot, itemId, state, queue, visited);
                            }
                        }
                        else if (hotspot.kind == "pickup" || hotspot.kind == "inspect" || hotspot.kind == "goal")
                        {
                            var next = state.Clone();
                            ApplyBfsEffects(hotspot.effects, next, null);
                            next.depth = state.depth + 1;
                            if (!next.SameAs(state) && visited.Add(next.Key()))
                            {
                                queue.Enqueue(next);
                            }
                        }
                    }
                }
            }

            if (limitReached)
            {
                report.Warning("bfs.limit",
                    "BFS 达到状态上限 " + MaxBfsStates + "，可达性结果可能不完整。", "goals");
                return;
            }

            if (!reachedGoal)
            {
                report.Error("bfs.goals", "按当前状态位/物品规则，goals 不可达。", "goals");
            }

            foreach (var pair in mechanisms)
            {
                if (!reachableSolved.Contains(pair.Key))
                {
                    report.Error("bfs.mechanism",
                        "机关在任何可达状态下都无法解开：" + pair.Key, "mechanisms");
                }
            }

            foreach (var itemId in itemIds)
            {
                if (!reachableItems.Contains(itemId))
                {
                    report.Warning("bfs.item",
                        "物品在任何可达状态下都无法获得：" + itemId, "items");
                }
            }
        }

        private static void TryBfsUseTarget(Hotspot hotspot, string selectedItem, SearchState state,
            Queue<SearchState> queue, HashSet<string> visited)
        {
            var rule = FindBfsRule(hotspot, selectedItem, state);
            if (rule == null)
            {
                return;
            }
            var next = state.Clone();
            ApplyBfsEffects(rule.effects, next, selectedItem);
            next.depth = state.depth + 1;
            if (!next.SameAs(state) && visited.Add(next.Key()))
            {
                queue.Enqueue(next);
            }
        }

        private static Rule FindBfsRule(Hotspot hotspot, string selectedItem, SearchState state)
        {
            if (hotspot.rules == null)
            {
                return null;
            }
            for (var i = 0; i < hotspot.rules.Length; i++)
            {
                var rule = hotspot.rules[i];
                if (rule == null || !BfsConditions(rule.requires, rule.forbids, state))
                {
                    continue;
                }
                if (rule.accepts == null || rule.accepts.Length == 0)
                {
                    return rule;
                }
                if (!string.IsNullOrEmpty(selectedItem) && Contains(rule.accepts, selectedItem))
                {
                    return rule;
                }
            }
            return null;
        }

        private static bool BfsVisible(Hotspot hotspot, SearchState state)
        {
            return BfsConditions(hotspot.requires, hotspot.forbids, state);
        }

        private static bool BfsConditions(string[] requires, string[] forbids, SearchState state)
        {
            if (requires != null)
            {
                for (var i = 0; i < requires.Length; i++)
                {
                    if (!state.flags.Contains(requires[i]))
                    {
                        return false;
                    }
                }
            }
            if (forbids != null)
            {
                for (var i = 0; i < forbids.Length; i++)
                {
                    if (state.flags.Contains(forbids[i]))
                    {
                        return false;
                    }
                }
            }
            return true;
        }

        private static void ApplyBfsEffects(Effect[] effects, SearchState state, string selectedItem)
        {
            if (effects == null)
            {
                return;
            }
            for (var i = 0; i < effects.Length; i++)
            {
                var effect = effects[i];
                if (effect == null)
                {
                    continue;
                }
                switch (effect.op)
                {
                    case "give_item":
                        if (!string.IsNullOrEmpty(effect.item)) state.inventory.Add(effect.item);
                        break;
                    case "consume_item":
                        if (!string.IsNullOrEmpty(effect.item)) state.inventory.Remove(effect.item);
                        break;
                    case "consume_selected":
                        if (!string.IsNullOrEmpty(selectedItem)) state.inventory.Remove(selectedItem);
                        break;
                    case "set_flag":
                        if (!string.IsNullOrEmpty(effect.flag)) state.flags.Add(effect.flag);
                        break;
                    case "clear_flag":
                        if (!string.IsNullOrEmpty(effect.flag)) state.flags.Remove(effect.flag);
                        break;
                }
            }
        }

        private static void ApplyBfsFlagsAndItems(string[] flags, string[] items, SearchState state)
        {
            if (flags != null)
            {
                for (var i = 0; i < flags.Length; i++)
                {
                    if (!string.IsNullOrEmpty(flags[i])) state.flags.Add(flags[i]);
                }
            }
            if (items != null)
            {
                for (var i = 0; i < items.Length; i++)
                {
                    if (!string.IsNullOrEmpty(items[i])) state.inventory.Add(items[i]);
                }
            }
        }

        // --------------------------------------------------------------- helpers

        private static bool SwitchExists(SwitchModel[] switches, string id)
        {
            return FindSwitch(switches, id) != null;
        }

        private static SwitchModel FindSwitch(SwitchModel[] switches, string id)
        {
            if (switches == null || string.IsNullOrEmpty(id))
            {
                return null;
            }
            for (var i = 0; i < switches.Length; i++)
            {
                if (switches[i] != null && switches[i].id == id)
                {
                    return switches[i];
                }
            }
            return null;
        }

        private static bool Contains(string[] values, string value)
        {
            if (values == null)
            {
                return false;
            }
            for (var i = 0; i < values.Length; i++)
            {
                if (values[i] == value)
                {
                    return true;
                }
            }
            return false;
        }

        private static bool IsValidColor(string color)
        {
            if (string.IsNullOrEmpty(color) || color[0] != '#')
            {
                return false;
            }
            if (color.Length != 7 && color.Length != 9)
            {
                return false;
            }
            for (var i = 1; i < color.Length; i++)
            {
                var c = color[i];
                var hex = (c >= '0' && c <= '9') || (c >= 'a' && c <= 'f') || (c >= 'A' && c <= 'F');
                if (!hex)
                {
                    return false;
                }
            }
            return true;
        }
    }
}
