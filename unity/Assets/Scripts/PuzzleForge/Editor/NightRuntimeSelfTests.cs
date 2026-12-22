#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEngine;
using PuzzleForge.Night;

namespace PuzzleForge.Editor
{
    /// <summary>
    /// Editor-only regression tests for M1. No NUnit dependency is required.
    /// Menu: PuzzleForge > Run Night Runtime Self Tests
    /// CLI:  -executeMethod PuzzleForge.Editor.NightRuntimeSelfTests.RunAll
    /// </summary>
    public static class NightRuntimeSelfTests
    {
        private const string RuleTestJson = @"{
  ""schema_version"": 1,
  ""script_id"": ""rule_test"",
  ""template_id"": """",
  ""title"": ""rule test"",
  ""rooms"": [{
    ""id"": ""r"",
    ""name"": ""R"",
    ""background"": ""tool_room"",
    ""hotspots"": [
      {
        ""id"": ""item_a"", ""label"": ""A"", ""kind"": ""pickup"",
        ""rect"": [0.10, 0.10, 0.10, 0.10],
        ""requires"": [], ""forbids"": [""a_taken""],
        ""effects"": [
          {""op"": ""give_item"", ""item"": ""a""},
          {""op"": ""set_flag"", ""flag"": ""a_taken""}
        ],
        ""rules"": []
      },
      {
        ""id"": ""item_b"", ""label"": ""B"", ""kind"": ""pickup"",
        ""rect"": [0.25, 0.10, 0.10, 0.10],
        ""requires"": [], ""forbids"": [""b_taken""],
        ""effects"": [
          {""op"": ""give_item"", ""item"": ""b""},
          {""op"": ""set_flag"", ""flag"": ""b_taken""}
        ],
        ""rules"": []
      },
      {
        ""id"": ""gate"", ""label"": ""Gate"", ""kind"": ""use_target"",
        ""rect"": [0.45, 0.10, 0.15, 0.15],
        ""message"": ""gate-message"", ""reject_message"": ""gate-reject"",
        ""requires"": [], ""forbids"": [],
        ""effects"": [],
        ""rules"": [
          {
            ""requires"": [], ""forbids"": [""opened""], ""accepts"": [""a""],
            ""effects"": [
              {""op"": ""consume_item"", ""item"": ""a""},
              {""op"": ""set_flag"", ""flag"": ""opened""},
              {""op"": ""message"", ""text"": ""opened-by-item""}
            ]
          },
          {
            ""requires"": [""opened""], ""forbids"": [], ""accepts"": [],
            ""effects"": [
              {""op"": ""message"", ""text"": ""already-open""}
            ]
          }
        ]
      }
    ]
  }],
  ""items"": [
    {""id"": ""a"", ""label"": ""A""},
    {""id"": ""b"", ""label"": ""B""}
  ],
  ""mechanisms"": [],
  ""goals"": [""opened""],
  ""narrative"": {""intro"": """", ""outro"": """", ""memory"": """", ""hints"": []},
  ""meta"": {}
}";

        private static int _failures;
        private static int _assertions;

        [MenuItem("PuzzleForge/Run Night Runtime Self Tests")]
        public static void RunAll()
        {
            _failures = 0;
            _assertions = 0;

            RunSection("validate shipped scripts", TestValidateShippedScripts);
            RunSection("night1 walkthrough and events", TestNight1Walkthrough);
            RunSection("snapshot / restore", TestSnapshotRestore);
            RunSection("use_target rule branches", TestUseTargetBranches);
            RunSection("multi-room example / switch / slider", TestExampleScript);
            RunSection("mirror light solver", TestMirrorLight);
            RunSection("validator finds broken scripts", TestBadScript);

            if (_failures > 0)
            {
                var message = "[NightSelfTests] FAILED: " + _failures + " of " + _assertions + " assertion(s).";
                Debug.LogError(message);
                throw new InvalidOperationException(message);
            }
            Debug.Log("[NightSelfTests] PASS: " + _assertions + " assertion(s).");
        }

        private static void RunSection(string name, Action test)
        {
            var before = _failures;
            Debug.Log("[NightSelfTests] -- " + name);
            try
            {
                test();
            }
            catch (Exception ex)
            {
                _failures++;
                Debug.LogError("[NightSelfTests] EXCEPTION in '" + name + "': " + ex);
            }
            if (_failures == before)
            {
                Debug.Log("[NightSelfTests] OK: " + name);
            }
        }

        private static void Check(bool condition, string message)
        {
            _assertions++;
            if (!condition)
            {
                _failures++;
                Debug.LogError("[NightSelfTests] FAIL: " + message);
            }
        }

        // ----------------------------------------------------------------- tests

        private static void TestValidateShippedScripts()
        {
            var night = LoadResourceScript("night1");
            var nightReport = SceneScriptValidator.Validate(night, true);
            Check(nightReport.ErrorCount == 0, "night1 validator errors: " + nightReport.ErrorCount);
            Check(nightReport.WarningCount == 0, "night1 validator warnings: " + nightReport.WarningCount + "\n" + nightReport);

            for (var variant = 2; variant <= 4; variant++)
            {
                var variantScript = LoadResourceScript("night1_v" + variant);
                var variantReport = SceneScriptValidator.Validate(variantScript, true);
                Check(variantReport.ErrorCount == 0,
                    "night1_v" + variant + " validator errors: " + variantReport.ErrorCount);
                Check(variantReport.WarningCount == 0,
                    "night1_v" + variant + " validator warnings: " + variantReport.WarningCount +
                    "\n" + variantReport);
            }

            var example = LoadResourceScript("example_multirooms");
            var exampleReport = SceneScriptValidator.Validate(example, true);
            Check(exampleReport.ErrorCount == 0, "example validator errors: " + exampleReport.ErrorCount);
            Check(exampleReport.WarningCount == 0,
                "example validator warnings: " + exampleReport.WarningCount + "\n" + exampleReport);
            Check(example.rooms.Length == 2, "example should have two rooms");
        }

        private static void TestNight1Walkthrough()
        {
            var script = LoadResourceScript("night1");
            var runtime = new SceneRuntime();
            runtime.Load(script);
            var events = new List<SceneEvent>();
            runtime.OnEvent += events.Add;

            Check(runtime.HintsTotal == 3, "night1 should have 3 hints");
            Check(runtime.PendingHints.Length == 3, "three hints should be pending");
            Check(runtime.RequestHint() == script.narrative.hints[0], "hint 1 text");
            Check(runtime.PendingHints.Length == 2, "two hints should be pending");
            Check(runtime.RequestHint() == script.narrative.hints[1], "hint 2 text");
            Check(runtime.RequestHint() == script.narrative.hints[2], "hint 3 text");
            Check(runtime.RequestHint() == null, "fourth hint should be null");
            Check(runtime.PendingHints.Length == 0, "no hints should remain");

            // not selected / not opened
            var result = runtime.Interact("toolbox");
            Check(result.Handled, "toolbox click should be handled");
            Check(runtime.LastMessage == "工具箱被锈死了，得找东西撬开。", "toolbox locked message");
            Check(!runtime.HasFlag("toolbox_open"), "toolbox should still be closed");

            result = runtime.Interact("crowbar");
            Check(result.Handled && runtime.HasItem("crowbar"), "crowbar picked up");
            Check(!runtime.IsHotspotVisible("crowbar"), "crowbar hotspot hides after pickup");
            Check(!runtime.IsHotspotVisible("recess"), "recess starts hidden");

            // selected correct item / not opened
            runtime.SelectItem("crowbar");
            result = runtime.Interact("toolbox");
            Check(result.Handled, "toolbox with crowbar handled");
            Check(!runtime.HasItem("crowbar"), "crowbar consumed");
            Check(runtime.HasItem("screwdriver") && runtime.HasItem("matches"), "toolbox gives screwdriver and matches");
            Check(runtime.HasFlag("toolbox_open"), "toolbox now open");
            Check(runtime.LastMessage == "你撬开了工具箱：一把螺丝刀，一盒火柴。", "toolbox success message");
            Check(!runtime.IsHotspotVisible("toolbox") && runtime.IsHotspotVisible("toolbox_open"),
                "closed toolbox is replaced by the opened state");

            // not selected / opened
            result = runtime.Interact("toolbox_open");
            Check(runtime.LastMessage == "工具箱里已经空了。", "opened toolbox empty message");

            // selected wrong item / opened
            runtime.SelectItem("screwdriver");
            var beforeEvents = events.Count;
            result = runtime.Interact("toolbox_open");
            Check(runtime.LastMessage == "工具箱里已经空了。", "opened toolbox with selected item");
            Check(runtime.HasItem("screwdriver"), "the wrong item is not consumed");
            Check(HasEvent(events, beforeEvents, "item_used", "toolbox_open", "screwdriver", false),
                "wrong item should emit item_used accepted=false");

            // map needs screwdriver (still selected)
            result = runtime.Interact("tide_map");
            Check(runtime.HasFlag("map_removed"), "tide map removed");
            Check(runtime.HasItem("lamp_wick"), "map gives lamp wick");
            Check(runtime.IsHotspotVisible("recess"), "recess appears after map removed");
            Check(!runtime.IsHotspotVisible("tide_map"), "tide map hides after removal");
            Check(!runtime.HasItem("screwdriver"), "screwdriver consumed by map");

            // mechanism: wrong then right
            result = runtime.Interact("drawer");
            Check(result.MechanismOpened && result.Mechanism != null && result.Mechanism.id == "drawer_lock",
                "mirror box opens mechanism panel");
            var wrong = runtime.SubmitMechanism("drawer_lock", new[] { "/", "/", "/" });
            Check(!wrong.Correct, "wrong mirror answer is rejected");
            Check(!runtime.IsMechanismSolved("drawer_lock"), "mirror is not solved after wrong answer");
            Check(runtime.LastMessage == "镜片转动了，但光还没有照进匣子。", "mirror reject message");
            var right = runtime.SubmitMechanism("drawer_lock", new[] { "\\", "\\", "/" });
            Check(right.Correct, "right mirror answer is accepted");
            Check(runtime.HasItem("kerosene"), "lock reward gives kerosene");
            Check(runtime.IsHotspotVisible("drawer_empty") && !runtime.IsHotspotVisible("drawer"),
                "drawer swaps to the empty inspect hotspot");

            // lamp: wick -> kerosene -> matches
            runtime.SelectItem("lamp_wick");
            runtime.Interact("lamp");
            Check(runtime.HasFlag("lamp_wicked") && !runtime.HasItem("lamp_wick"), "lamp wick installed");
            runtime.SelectItem("kerosene");
            runtime.Interact("lamp");
            Check(runtime.HasFlag("kerosene_in_lamp") && !runtime.HasItem("kerosene"), "kerosene poured");
            runtime.SelectItem("matches");
            runtime.Interact("lamp");
            Check(runtime.HasFlag("lamp_lit") && runtime.HasItem("lantern"), "lamp lit and lantern given");
            Check(runtime.IsHotspotVisible("lamp_glow"), "lamp glow appears");
            Check(!runtime.Completed, "not complete before signal stand");

            // final goal
            runtime.SelectItem("lantern");
            result = runtime.Interact("signal_stand");
            Check(result.Handled && result.CompletedNow, "final interaction completes the night");
            Check(runtime.Completed, "runtime Completed");
            Check(runtime.HasFlag("lantern_placed"), "lantern placed flag");
            Check(runtime.IsHotspotVisible("signal_beam"), "signal beam appears");
            Check(!runtime.IsHotspotVisible("signal_stand"), "signal stand hides after placement");

            Check(CountEvents(events, "hint_opened") == 3, "three hint events");
            Check(CountEvents(events, "mechanism_attempt") == 2, "two mechanism attempts");
            Check(CountEvents(events, "mechanism_solved") == 1, "one mechanism solved");
            Check(CountEvents(events, "day_completed") == 1, "day_completed emitted exactly once");
            Check(HasEventType(events, "hotspot_clicked") && HasEventType(events, "item_picked") &&
                  HasEventType(events, "item_used"), "click / pickup / use events present");

            var attemptValues = new List<int>();
            var hintValues = new List<int>();
            for (var i = 0; i < events.Count; i++)
            {
                if (events[i].type == "mechanism_attempt") attemptValues.Add(events[i].value);
                if (events[i].type == "hint_opened") hintValues.Add(events[i].value);
            }
            Check(attemptValues.Count == 2 && attemptValues[0] == 1 && attemptValues[1] == 2,
                "attempt numbers increment from 1");
            Check(hintValues.Count == 3 && hintValues[0] == 1 && hintValues[1] == 2 && hintValues[2] == 3,
                "hint levels increment from 1");

            var completedSnapshot = runtime.Snapshot();
            runtime.Reset();
            Check(!runtime.Completed && !runtime.HasItem("lantern") && runtime.HintsUsed == 0,
                "Reset clears completion, inventory and hints");
            Check(runtime.IsHotspotVisible("crowbar") && !runtime.IsHotspotVisible("recess"),
                "Reset restores initial visibility");
            Check(completedSnapshot.flags.Length > 0, "completed snapshot has flags");
        }

        private static void TestSnapshotRestore()
        {
            var script = LoadResourceScript("night1");
            var original = new SceneRuntime();
            original.Load(script);
            PlayNight1ToLanternSelected(original);
            Check(!original.Completed, "original reaches lantern selection without completing");
            var state = original.Snapshot();
            Check(state.selected_item == "lantern", "snapshot keeps selected lantern");
            Check(Array.IndexOf(state.inventory, "lantern") >= 0, "snapshot keeps lantern in inventory");
            Check(Array.IndexOf(state.solved_mechanisms, "drawer_lock") >= 0, "snapshot keeps solved mechanism");

            var restored = new SceneRuntime();
            restored.Load(script);
            var events = new List<SceneEvent>();
            restored.OnEvent += events.Add;
            restored.Restore(state);
            Check(!restored.Completed, "restored pre-completion state is not complete");
            Check(restored.SelectedItem == "lantern", "selection restored");
            Check(restored.HasItem("lantern") && restored.HasFlag("lamp_lit") &&
                  restored.IsMechanismSolved("drawer_lock"), "inventory, flags and mechanisms restored");

            var result = restored.Interact("signal_stand");
            Check(result.CompletedNow && restored.Completed, "restored state can finish the night");
            Check(CountEvents(events, "day_completed") == 1, "restored runtime emits day_completed once");

            var completedState = restored.Snapshot();
            var restoredCompleted = new SceneRuntime();
            restoredCompleted.Load(script);
            var completedEvents = new List<SceneEvent>();
            restoredCompleted.OnEvent += completedEvents.Add;
            restoredCompleted.Restore(completedState);
            Check(restoredCompleted.Completed, "completed state restored as Completed");
            Check(CountEvents(completedEvents, "day_completed") == 0,
                "restoring a completed state does not re-emit day_completed");
        }

        private static void TestUseTargetBranches()
        {
            var script = SceneScriptLoader.LoadFromJson(RuleTestJson);
            var runtime = new SceneRuntime();
            runtime.Load(script);

            // not selected / not opened -> fallback hotspot message
            runtime.Interact("gate");
            Check(runtime.LastMessage == "gate-message", "no selection, closed gate uses message");

            runtime.Interact("item_a");
            runtime.Interact("item_b");
            Check(runtime.HasItem("a") && runtime.HasItem("b"), "test items picked");

            // selected wrong item / not opened -> reject_message
            runtime.SelectItem("b");
            var before = runtime.Snapshot();
            runtime.Interact("gate");
            Check(runtime.LastMessage == "gate-reject", "wrong selected item uses reject_message");
            Check(runtime.HasItem("b"), "wrong selected item remains in inventory");
            Check(runtime.Snapshot().flags.Length == before.flags.Length, "wrong item changes no flags");

            // selected correct item / not opened -> first matching rule
            runtime.SelectItem("a");
            runtime.Interact("gate");
            Check(runtime.LastMessage == "opened-by-item", "accepting rule message");
            Check(runtime.HasFlag("opened") && !runtime.HasItem("a"), "rule consumes item and sets flag");

            // not selected / opened -> opened rule
            runtime.Interact("gate");
            Check(runtime.LastMessage == "already-open", "opened rule with no selection");

            // selected wrong item / opened -> empty accepts rule still matches
            runtime.SelectItem("b");
            var beforeOpened = runtime.Snapshot();
            runtime.Interact("gate");
            Check(runtime.LastMessage == "already-open", "opened rule with a selected item");
            Check(runtime.HasItem("b") && runtime.Snapshot().flags.Length == beforeOpened.flags.Length,
                "opened fallback does not consume the wrong item");
        }

        private static void TestExampleScript()
        {
            var script = LoadResourceScript("example_multirooms");
            var runtime = new SceneRuntime();
            runtime.Load(script);
            Check(script.rooms.Length == 2, "example loads two rooms");
            Check(script.clues.Length == 2, "example has two clue cards");
            Check(runtime.Snapshot().clues.Length == 0, "example starts with an empty notebook");

            runtime.Interact("tide_note");
            Check(runtime.HasClue("clue_switch_order"), "tide_note collects the switch-order clue");
            runtime.Interact("valve_note");
            Check(runtime.HasClue("clue_valve_setting"), "valve_note collects the valve clue");
            var clue = runtime.GetClueModel("clue_valve_setting");
            Check(clue != null && clue.text.Contains("第四格"), "clue card keeps its own text");
            Check(clue != null && clue.mechanism_id == "valve_dial", "clue card names its target mechanism");
            var clueSnapshot = runtime.Snapshot();
            runtime.Restore(clueSnapshot);
            Check(runtime.HasClue("clue_switch_order") && runtime.HasClue("clue_valve_setting"),
                "clue cards survive a SceneState snapshot/restore");

            runtime.Interact("crank");
            Check(runtime.HasItem("crank"), "crank picked");

            var open = runtime.Interact("breaker");
            Check(open.MechanismOpened && open.Mechanism.id == "breaker_seq", "switch mechanism opens");
            var wrongSwitch = runtime.SubmitMechanism("breaker_seq", new[] { "red", "blue", "green" });
            Check(!wrongSwitch.Correct && !runtime.IsMechanismSolved("breaker_seq"),
                "wrong switch order is rejected");
            var rightSwitch = runtime.SubmitMechanism("breaker_seq", new[] { "blue", "red", "green" });
            Check(rightSwitch.Correct && runtime.HasFlag("breaker_on"), "switch sequence accepted");

            Check(runtime.IsHotspotVisible("generator"), "generator visible after breaker");
            runtime.SelectItem("crank");
            runtime.Interact("generator");
            Check(runtime.HasFlag("power_on") && !runtime.HasItem("crank"), "generator consumes crank");

            var valve = runtime.Interact("valve");
            Check(valve.MechanismOpened && valve.Mechanism.id == "valve_dial", "slider mechanism opens");
            Check(runtime.IsAnswerCorrect(valve.Mechanism, new[] { "4.0" }),
                "slider numeric answers compare by value");
            var wrongValve = runtime.SubmitMechanism("valve_dial", new[] { "3" });
            Check(!wrongValve.Correct, "wrong valve value rejected");
            var rightValve = runtime.SubmitMechanism("valve_dial", new[] { "4" });
            Check(rightValve.Correct && runtime.HasFlag("valve_set"), "valve value accepted");

            Check(runtime.IsHotspotVisible("signal_lamp"), "goal hotspot visible when requirements met");
            var goal = runtime.Interact("signal_lamp");
            Check(goal.CompletedNow && runtime.Completed, "goal hotspot completes the example");
        }

        private static void TestMirrorLight()
        {
            var script = LoadResourceScript("night1");
            var mechanism = script.mechanisms[0];
            Check(mechanism.type == "mirror_light", "night1 uses mirror_light");
            Check(mechanism.@params != null && mechanism.@params.mirrors != null &&
                  mechanism.@params.mirrors.Length == 3, "night1 has three mirrors");
            Check(MirrorLightSolver.IsSolved(mechanism.@params, mechanism.answer),
                "stored mirror answer reaches the target");
            Check(!MirrorLightSolver.IsSolved(mechanism.@params, new[] { "/", "/", "/" }),
                "initial all-slash state is not already solved");
            Check(MirrorLightSolver.SolutionCount(mechanism.@params, 2) == 1,
                "night1 mirror layout has one solution");
            var visualPath = new List<MirrorBeamStep>();
            Check(MirrorLightSolver.Trace(mechanism.@params, mechanism.answer, visualPath) &&
                  visualPath.Count > 0 &&
                  visualPath[visualPath.Count - 1].row == mechanism.@params.target.row &&
                  visualPath[visualPath.Count - 1].col == mechanism.@params.target.col,
                "trace includes the receiver cell for the visual beam");
            for (var variant = 2; variant <= 4; variant++)
            {
                var variantScript = LoadResourceScript("night1_v" + variant);
                var variantMechanism = variantScript.mechanisms[0];
                Check(variantMechanism.type == "mirror_light",
                    "night1_v" + variant + " uses mirror_light");
                Check(MirrorLightSolver.IsSolved(variantMechanism.@params, variantMechanism.answer),
                    "night1_v" + variant + " answer reaches the target");
                Check(MirrorLightSolver.SolutionCount(variantMechanism.@params, 2) == 1,
                    "night1_v" + variant + " layout has one solution");
            }
        }

        private static void TestBadScript()
        {
            var bad = new SceneScript
            {
                schema_version = 1,
                script_id = "bad",
                rooms = new[]
                {
                    new Room
                    {
                        id = "r",
                        name = "R",
                        background = "unknown",
                        hotspots = new[]
                        {
                            new Hotspot
                            {
                                id = "h",
                                label = "H",
                                kind = "inspect",
                                rect = new[] { 0.9f, 0.9f, 0.5f, 0.5f },
                                requires = new[] { "missing_flag" }
                            }
                        }
                    }
                },
                items = new[] { new ItemModel { id = "never_given", label = "X" } },
                mechanisms = new Mechanism[0],
                goals = new[] { "never_set" },
                narrative = new Narrative { hints = new string[0] },
                meta = new MetaModel()
            };

            var report = SceneScriptValidator.Validate(bad, true);
            Check(report.HasErrors, "broken script produces errors");
            Check(HasCode(report, "goal.unproducible"), "goal producer error");
            Check(HasCode(report, "hotspot.rect"), "rect range error");
            Check(HasCode(report, "item.unobtainable"), "unobtainable item error");
            Check(HasCode(report, "flag.requires.unproducible"), "unproducible requires flag error");
        }

        // ---------------------------------------------------------------- helpers

        private static SceneScript LoadResourceScript(string resourceName)
        {
            var path = Path.Combine(Application.dataPath, "Resources", "night_scripts", resourceName + ".json");
            if (!File.Exists(path))
            {
                path = Path.Combine(Application.dataPath, "Resources", "night_variants", resourceName + ".json");
            }
            return SceneScriptLoader.LoadFromFile(path);
        }

        private static void PlayNight1ToLanternSelected(SceneRuntime runtime)
        {
            runtime.Interact("crowbar");
            runtime.SelectItem("crowbar");
            runtime.Interact("toolbox");
            runtime.SelectItem("screwdriver");
            runtime.Interact("tide_map");
            runtime.Interact("drawer");
            runtime.SubmitMechanism("drawer_lock", new[] { "\\", "\\", "/" });
            runtime.SelectItem("lamp_wick");
            runtime.Interact("lamp");
            runtime.SelectItem("kerosene");
            runtime.Interact("lamp");
            runtime.SelectItem("matches");
            runtime.Interact("lamp");
            runtime.SelectItem("lantern");
        }

        private static bool HasCode(SceneValidationReport report, string code)
        {
            for (var i = 0; i < report.Issues.Count; i++)
            {
                if (report.Issues[i].code == code)
                {
                    return true;
                }
            }
            return false;
        }

        private static int CountEvents(List<SceneEvent> events, string type)
        {
            var count = 0;
            for (var i = 0; i < events.Count; i++)
            {
                if (events[i].type == type)
                {
                    count++;
                }
            }
            return count;
        }

        private static bool HasEventType(List<SceneEvent> events, string type)
        {
            for (var i = 0; i < events.Count; i++)
            {
                if (events[i].type == type)
                {
                    return true;
                }
            }
            return false;
        }

        private static bool HasEvent(List<SceneEvent> events, int startIndex, string type, string hotspotId,
            string itemId, bool correct)
        {
            for (var i = startIndex; i < events.Count; i++)
            {
                var e = events[i];
                if (e.type == type && e.hotspot_id == hotspotId && e.item_id == itemId && e.correct == correct)
                {
                    return true;
                }
            }
            return false;
        }
    }
}
#endif
